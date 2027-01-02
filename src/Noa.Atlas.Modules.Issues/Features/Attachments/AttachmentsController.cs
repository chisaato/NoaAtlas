using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.Attachments;

[ApiController]
[Route("api/attachments")]
public sealed class AttachmentsController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    IPermissionEvaluator permissionEvaluator,
    IObjectStorageService objectStorage,
    IOptions<StorageOptions> storageOptions,
    TimeProvider timeProvider,
    ILogger<AttachmentsController> logger) : ControllerBase
{
    private const long FormRequestLimitBytes = 64L * 1024 * 1024;

    public sealed class UploadAttachmentForm
    {
        public IFormFile? File { get; set; }
        public Guid? ProjectId { get; set; }
        public Guid? TaskId { get; set; }
    }

    public sealed record AttachmentResponse(
        Guid Id,
        string FileName,
        string ContentType,
        long SizeBytes,
        string Sha256,
        bool IsImage,
        string Url,
        Guid? ProjectId,
        Guid? TaskId,
        Guid UploadedByPrincipalId,
        DateTimeOffset CreatedAt);

    [HttpPost]
    [EndpointName("uploadAttachment")]
    [AllowAuthenticatedSelf]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(FormRequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = FormRequestLimitBytes)]
    [ProducesResponseType<AttachmentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AttachmentResponse>> Upload(
        [FromForm] UploadAttachmentForm form,
        CancellationToken ct)
    {
        if (!objectStorage.IsConfigured)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new ApiErrorResponse("storage_not_configured", "对象存储未配置，无法上传附件。"));
        }

        if (form.File is null || form.File.Length <= 0)
        {
            return BadRequest(new ApiErrorResponse("empty_file", "请选择非空文件上传。"));
        }

        var maxBytes = storageOptions.Value.MaxFileSizeBytes > 0
            ? storageOptions.Value.MaxFileSizeBytes
            : 10L * 1024 * 1024;

        if (form.File.Length > maxBytes)
        {
            return StatusCode(
                StatusCodes.Status413PayloadTooLarge,
                new ApiErrorResponse("file_too_large", $"文件大小超出上限（最大 {maxBytes} 字节）。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var resolvedProjectId = form.ProjectId;
        var resolvedTaskId = form.TaskId;

        if (resolvedTaskId.HasValue)
        {
            var task = await db.Tasks
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == resolvedTaskId.Value, ct);
            if (task is null)
            {
                return NotFound(new ApiErrorResponse("task_not_found", "未找到指定的任务。"));
            }

            if (resolvedProjectId.HasValue && task.ProjectId != resolvedProjectId.Value)
            {
                return BadRequest(new ApiErrorResponse("project_task_mismatch", "指定的任务不属于该项目。"));
            }

            if (!current.IsInstanceAdmin &&
                !(await permissionEvaluator.EvaluateTaskAsync(current.PrincipalId, task, AtlasPermissions.AttachmentUpload, ct)).Allowed)
            {
                return Forbid();
            }

            resolvedProjectId = task.ProjectId;
        }
        else if (resolvedProjectId.HasValue)
        {
            var projectExists = await db.Projects
                .AsNoTracking()
                .AnyAsync(p => p.Id == resolvedProjectId.Value, ct);
            if (!projectExists)
            {
                return NotFound(new ApiErrorResponse("project_not_found", "未找到指定的项目。"));
            }

            if (!current.IsInstanceAdmin &&
                !(await permissionEvaluator.EvaluateProjectAsync(current.PrincipalId, resolvedProjectId.Value, AtlasPermissions.AttachmentUpload, taskActor: null, ct)).Allowed)
            {
                return Forbid();
            }
        }

        var payload = await ReadBoundedBytesAsync(form.File, maxBytes, ct);
        if (payload is null)
        {
            return StatusCode(
                StatusCodes.Status413PayloadTooLarge,
                new ApiErrorResponse("file_too_large", $"文件大小超出上限（最大 {maxBytes} 字节）。"));
        }

        if (payload.Length == 0)
        {
            return BadRequest(new ApiErrorResponse("empty_file", "上传文件不能为空。"));
        }

        var sanitizedName = AttachmentContentValidator.SanitizeFileName(form.File.FileName);
        var validation = AttachmentContentValidator.ValidateAndDetect(payload, sanitizedName, form.File.ContentType);
        if (!validation.IsValid || validation.ContentType is null)
        {
            return BadRequest(new ApiErrorResponse(
                validation.ErrorCode ?? "unsupported_media_type",
                validation.ErrorMessage ?? "不支持的文件类型。"));
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(payload));
        var now = timeProvider.GetUtcNow();
        var id = Guid.CreateVersion7();
        var objectKey = $"attachments/{now:yyyy}/{now:MM}/{id:D}";

        await using (var uploadStream = new MemoryStream(payload, writable: false))
        {
            await objectStorage.PutObjectAsync(objectKey, uploadStream, validation.ContentType, payload.LongLength, ct);
        }

        var attachment = new Attachment
        {
            Id = id,
            ProjectId = resolvedProjectId,
            TaskId = resolvedTaskId,
            ObjectKey = objectKey,
            FileName = sanitizedName,
            ContentType = validation.ContentType,
            SizeBytes = payload.LongLength,
            Sha256 = sha256,
            UploadedByPrincipalId = current.PrincipalId,
            CreatedAt = now
        };

        db.Attachments.Add(attachment);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            try
            {
                await objectStorage.DeleteObjectAsync(objectKey, CancellationToken.None);
            }
            catch (Exception cleanupEx)
            {
                logger.LogWarning(cleanupEx, "数据库落库失败后清理 S3 对象失败: {ObjectKey}", objectKey);
            }
            throw;
        }

        var response = ToResponse(attachment);
        return Created(response.Url, response);
    }

    [HttpGet("{id:guid}")]
    [EndpointName("downloadAttachment")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var attachment = await db.Attachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id, ct);
        if (attachment is null)
        {
            return NotFound(new ApiErrorResponse("attachment_not_found", "未找到指定的附件。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        if (!await CanReadAttachmentAsync(current, attachment, ct))
        {
            return Forbid();
        }

        var etagValue = $"\"{attachment.Sha256}\"";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, max-age=300";
        Response.Headers.ETag = etagValue;

        if (MatchesIfNoneMatch(Request.Headers.IfNoneMatch, etagValue))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        if (!objectStorage.IsConfigured)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new ApiErrorResponse("storage_not_configured", "对象存储未配置，无法读取附件。"));
        }

        var obj = await objectStorage.GetObjectAsync(attachment.ObjectKey, ct);
        if (obj is null)
        {
            return NotFound(new ApiErrorResponse("attachment_object_not_found", "附件对象不存在。"));
        }

        Response.RegisterForDisposeAsync(obj);

        var dispositionType = AttachmentContentValidator.IsImage(attachment.ContentType)
            ? "inline"
            : "attachment";
        var disposition = new ContentDispositionHeaderValue(dispositionType);
        disposition.SetHttpFileName(attachment.FileName);
        Response.Headers.ContentDisposition = disposition.ToString();

        return File(obj.Content, attachment.ContentType);
    }

    [HttpGet]
    [EndpointName("listAttachments")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType<IReadOnlyList<AttachmentResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<AttachmentResponse>>> List(
        [FromQuery] Guid? taskId,
        [FromQuery] Guid? projectId,
        CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var query = db.Attachments.AsNoTracking();

        if (taskId.HasValue)
        {
            var task = await db.Tasks
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == taskId.Value, ct);
            if (task is null)
            {
                return NotFound(new ApiErrorResponse("task_not_found", "未找到指定的任务。"));
            }

            if (projectId.HasValue && task.ProjectId != projectId.Value)
            {
                return BadRequest(new ApiErrorResponse("project_task_mismatch", "指定的任务不属于该项目。"));
            }

            if (!current.IsInstanceAdmin &&
                !(await permissionEvaluator.EvaluateTaskAsync(current.PrincipalId, task, AtlasPermissions.AttachmentView, ct)).Allowed)
            {
                return Forbid();
            }

            query = query.Where(a => a.TaskId == taskId.Value);
        }
        else if (projectId.HasValue)
        {
            var projectExists = await db.Projects
                .AsNoTracking()
                .AnyAsync(p => p.Id == projectId.Value, ct);
            if (!projectExists)
            {
                return NotFound(new ApiErrorResponse("project_not_found", "未找到指定的项目。"));
            }

            if (!current.IsInstanceAdmin &&
                !(await permissionEvaluator.EvaluateProjectAsync(current.PrincipalId, projectId.Value, AtlasPermissions.AttachmentView, taskActor: null, ct)).Allowed)
            {
                return Forbid();
            }

            query = query.Where(a => a.ProjectId == projectId.Value);
        }
        else if (!current.IsInstanceAdmin)
        {
            query = query.Where(a => a.UploadedByPrincipalId == current.PrincipalId);
        }

        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(ct);

        return Ok(items.Select(ToResponse).ToList());
    }

    [HttpDelete("{id:guid}")]
    [EndpointName("deleteAttachment")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var attachment = await db.Attachments.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (attachment is null)
        {
            return NotFound(new ApiErrorResponse("attachment_not_found", "未找到指定的附件。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        if (!await CanDeleteAttachmentAsync(current, attachment, ct))
        {
            return Forbid();
        }

        var objectKey = attachment.ObjectKey;
        db.Attachments.Remove(attachment);
        await db.SaveChangesAsync(ct);

        if (objectStorage.IsConfigured)
        {
            try
            {
                await objectStorage.DeleteObjectAsync(objectKey, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "删除附件记录后清理 S3 对象失败: {ObjectKey}", objectKey);
            }
        }

        return NoContent();
    }

    private async Task<bool> CanReadAttachmentAsync(
        PrincipalContext current,
        Attachment attachment,
        CancellationToken ct)
    {
        if (current.IsInstanceAdmin)
        {
            return true;
        }

        if (attachment.TaskId.HasValue)
        {
            var task = await db.Tasks
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == attachment.TaskId.Value, ct);
            if (task is not null)
            {
                return (await permissionEvaluator.EvaluateTaskAsync(current.PrincipalId, task, AtlasPermissions.AttachmentView, ct)).Allowed;
            }
        }

        if (attachment.ProjectId.HasValue)
        {
            return (await permissionEvaluator.EvaluateProjectAsync(
                current.PrincipalId, attachment.ProjectId.Value, AtlasPermissions.AttachmentView, taskActor: null, ct)).Allowed;
        }

        return attachment.UploadedByPrincipalId == current.PrincipalId;
    }

    private async Task<bool> CanDeleteAttachmentAsync(
        PrincipalContext current,
        Attachment attachment,
        CancellationToken ct)
    {
        if (current.IsInstanceAdmin || attachment.UploadedByPrincipalId == current.PrincipalId)
        {
            return true;
        }

        if (attachment.ProjectId.HasValue)
        {
            return (await permissionEvaluator.EvaluateProjectAsync(
                current.PrincipalId, attachment.ProjectId.Value, AtlasPermissions.AttachmentDelete, taskActor: null, ct)).Allowed;
        }

        if (attachment.TaskId.HasValue)
        {
            var task = await db.Tasks
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == attachment.TaskId.Value, ct);
            if (task is not null)
            {
                return (await permissionEvaluator.EvaluateTaskAsync(
                    current.PrincipalId, task, AtlasPermissions.AttachmentDelete, ct)).Allowed;
            }
        }

        return false;
    }

    private static async Task<byte[]?> ReadBoundedBytesAsync(IFormFile file, long maxBytes, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;

        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private static bool MatchesIfNoneMatch(Microsoft.Extensions.Primitives.StringValues headerValues, string etag)
    {
        foreach (var raw in headerValues)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part == "*") return true;
                var normalized = part.StartsWith("W/", StringComparison.OrdinalIgnoreCase)
                    ? part[2..].Trim()
                    : part;
                if (string.Equals(normalized, etag, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static AttachmentResponse ToResponse(Attachment a) => new(
        a.Id,
        a.FileName,
        a.ContentType,
        a.SizeBytes,
        a.Sha256,
        AttachmentContentValidator.IsImage(a.ContentType),
        $"/api/attachments/{a.Id:D}",
        a.ProjectId,
        a.TaskId,
        a.UploadedByPrincipalId,
        a.CreatedAt);
}
