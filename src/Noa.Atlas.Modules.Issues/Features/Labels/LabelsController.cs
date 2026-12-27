using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Labels;

[ApiController]
[Route("api/labels")]
public sealed class LabelsController(
    IssuesDbContext db,
    LabelSetService labelSetService,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    WorkspaceAccessService workspaceAccess,
    ProjectAccessService projectAccess,
    TimeProvider timeProvider) : ControllerBase
{
    public sealed record CreateLabelRequest(
        string Name,
        string? Color = "#64748b",
        string? Description = null,
        string? GroupKey = null,
        string? GroupName = null,
        int SortOrder = 50,
        Guid? LabelSetId = null);

    public sealed record UpdateLabelRequest(
        string? Name = null,
        string? Color = null,
        string? Description = null,
        bool ClearDescription = false,
        string? GroupKey = null,
        string? GroupName = null,
        bool ClearGroup = false,
        int? SortOrder = null);

    [HttpGet]
    [EndpointName("listLabels")]
    [ProducesResponseType(typeof(IReadOnlyList<TaskLabelResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<TaskLabelResponse>>> List(
        [FromQuery] Guid? projectId = null,
        [FromQuery] Guid? labelSetId = null,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Ok(Array.Empty<TaskLabelResponse>());
        }

        var workspaceId = wsResult.Workspace.Id;
        LabelSet? resolvedSet;

        if (labelSetId.HasValue)
        {
            resolvedSet = await db.LabelSets
                .AsNoTracking()
                .Include(ls => ls.Labels.OrderBy(l => l.SortOrder).ThenBy(l => l.Name))
                .FirstOrDefaultAsync(ls => ls.Id == labelSetId.Value && ls.WorkspaceId == workspaceId, ct);

            if (resolvedSet is null)
            {
                return NotFound(new ApiErrorResponse("label_set_not_found", "未找到指定的标签集。"));
            }
        }
        else if (projectId.HasValue)
        {
            var project = await db.Projects
                .AsNoTracking()
                .Where(p => p.Id == projectId.Value)
                .Select(p => new { p.Id, p.WorkspaceId })
                .FirstOrDefaultAsync(ct);

            if (project is null || project.WorkspaceId != workspaceId)
            {
                return NotFound(new ApiErrorResponse("project_not_found", "未找到指定的项目。"));
            }

            if (!await projectAccess.HasProjectAccessAsync(current.PrincipalId, projectId.Value, AclRole.Viewer, ct))
            {
                return Forbid();
            }

            resolvedSet = await labelSetService.ResolveProjectLabelSetAsync(projectId.Value, ct);
        }
        else
        {
            resolvedSet = await labelSetService.ResolveWorkspaceDefaultLabelSetAsync(workspaceId, ct);
        }

        if (resolvedSet is null)
        {
            return Ok(Array.Empty<TaskLabelResponse>());
        }

        var items = resolvedSet.Labels
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Name, StringComparer.Ordinal)
            .Select(l => TaskLabelsService.ToResponse(l, resolvedSet.Name))
            .ToList();

        return Ok(items);
    }

    [HttpPost]
    [EndpointName("createLabel")]
    [ProducesResponseType(typeof(TaskLabelResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskLabelResponse>> Create([FromBody] CreateLabelRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new ApiErrorResponse("invalid_name", "标签名称不能为空。"));
        }

        var name = req.Name.Trim();
        if (name.Length > 64)
        {
            return BadRequest(new ApiErrorResponse("invalid_name", "标签名称长度不能超过 64 个字符。"));
        }

        var color = string.IsNullOrWhiteSpace(req.Color) ? "#64748b" : req.Color.Trim();
        if (!TaskLabelsService.IsValidColor(color))
        {
            return BadRequest(new ApiErrorResponse("invalid_color", "标签颜色必须为合法的十六进制色值或语义色名。"));
        }

        var description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
        if (description is not null && description.Length > 256)
        {
            return BadRequest(new ApiErrorResponse("invalid_description", "标签描述长度不能超过 256 个字符。"));
        }

        var (groupKeyValid, normalizedGroupKey) = TaskLabelsService.NormalizeGroupKey(req.GroupKey);
        if (!groupKeyValid)
        {
            return BadRequest(new ApiErrorResponse("invalid_group_key", "groupKey 仅允许小写字母、数字、连字符或下划线（最多 48 字符）。"));
        }

        var groupName = normalizedGroupKey is null || string.IsNullOrWhiteSpace(req.GroupName)
            ? null
            : req.GroupName.Trim();
        if (groupName is not null && groupName.Length > 64)
        {
            return BadRequest(new ApiErrorResponse("invalid_group_name", "groupName 长度不能超过 64 个字符。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Forbid();
        }

        var workspaceId = wsResult.Workspace.Id;
        if (!await workspaceAccess.HasWorkspaceAccessAsync(current.PrincipalId, workspaceId, WorkspaceRole.Admin, ct))
        {
            return Forbid();
        }

        LabelSet? targetSet;
        if (req.LabelSetId.HasValue)
        {
            targetSet = await db.LabelSets
                .AsNoTracking()
                .FirstOrDefaultAsync(ls => ls.Id == req.LabelSetId.Value && ls.WorkspaceId == workspaceId, ct);
            if (targetSet is null)
            {
                return NotFound(new ApiErrorResponse("label_set_not_found", "未找到指定的标签集。"));
            }
        }
        else
        {
            targetSet = await labelSetService.ResolveWorkspaceDefaultLabelSetAsync(workspaceId, ct);
            if (targetSet is null)
            {
                targetSet = await LabelSetService.EnsureDefaultLabelSetAsync(db, workspaceId, timeProvider.GetUtcNow(), ct);
                await db.SaveChangesAsync(ct);
            }
        }

        var lowerName = name.ToLowerInvariant();
        if (await db.TaskLabels.AnyAsync(l => l.LabelSetId == targetSet.Id && l.Name.ToLower() == lowerName, ct))
        {
            return Conflict(new ApiErrorResponse("label_already_exists", $"标签集「{targetSet.Name}」中已存在名为 '{name}' 的标签。"));
        }

        var now = timeProvider.GetUtcNow();
        var entity = new TaskLabel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            LabelSetId = targetSet.Id,
            Name = name,
            Color = color,
            Description = description,
            GroupKey = normalizedGroupKey,
            GroupName = groupName,
            SortOrder = req.SortOrder,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.TaskLabels.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Conflict(new ApiErrorResponse("label_already_exists", $"标签集「{targetSet.Name}」中已存在名为 '{name}' 的标签。"));
        }

        return Created($"/api/labels/{entity.Id}", TaskLabelsService.ToResponse(entity, targetSet.Name));
    }

    [HttpPatch("{id:guid}")]
    [EndpointName("updateLabel")]
    [ProducesResponseType(typeof(TaskLabelResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskLabelResponse>> Update(Guid id, [FromBody] UpdateLabelRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var entity = await db.TaskLabels
            .Include(l => l.LabelSet)
            .FirstOrDefaultAsync(l => l.Id == id, ct);
        if (entity is null)
        {
            return NotFound(new ApiErrorResponse("label_not_found", "未找到指定的标签。"));
        }

        if (!await workspaceAccess.HasWorkspaceAccessAsync(current.PrincipalId, entity.WorkspaceId, WorkspaceRole.Admin, ct))
        {
            return Forbid();
        }

        if (req.Name is not null)
        {
            var nextName = req.Name.Trim();
            if (string.IsNullOrWhiteSpace(nextName) || nextName.Length > 64)
            {
                return BadRequest(new ApiErrorResponse("invalid_name", "标签名称不能为空且长度不能超过 64 个字符。"));
            }

            var lowerName = nextName.ToLowerInvariant();
            if (await db.TaskLabels.AnyAsync(l => l.Id != entity.Id && l.LabelSetId == entity.LabelSetId && l.Name.ToLower() == lowerName, ct))
            {
                return Conflict(new ApiErrorResponse("label_already_exists", $"同一标签集内已存在名为 '{nextName}' 的标签。"));
            }

            entity.Name = nextName;
        }

        if (req.Color is not null)
        {
            var nextColor = req.Color.Trim();
            if (!TaskLabelsService.IsValidColor(nextColor))
            {
                return BadRequest(new ApiErrorResponse("invalid_color", "标签颜色必须为合法的十六进制色值或语义色名。"));
            }
            entity.Color = nextColor;
        }

        if (req.ClearDescription)
        {
            entity.Description = null;
        }
        else if (req.Description is not null)
        {
            var nextDesc = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
            if (nextDesc is not null && nextDesc.Length > 256)
            {
                return BadRequest(new ApiErrorResponse("invalid_description", "标签描述长度不能超过 256 个字符。"));
            }
            entity.Description = nextDesc;
        }

        if (req.ClearGroup)
        {
            entity.GroupKey = null;
            entity.GroupName = null;
        }
        else
        {
            if (req.GroupKey is not null)
            {
                var (valid, normalized) = TaskLabelsService.NormalizeGroupKey(req.GroupKey);
                if (!valid)
                {
                    return BadRequest(new ApiErrorResponse("invalid_group_key", "groupKey 仅允许小写字母、数字、连字符或下划线（最多 48 字符）。"));
                }
                entity.GroupKey = normalized;
                if (normalized is null)
                {
                    entity.GroupName = null;
                }
            }

            if (req.GroupName is not null)
            {
                var nextGroupName = string.IsNullOrWhiteSpace(req.GroupName) ? null : req.GroupName.Trim();
                if (nextGroupName is not null && nextGroupName.Length > 64)
                {
                    return BadRequest(new ApiErrorResponse("invalid_group_name", "groupName 长度不能超过 64 个字符。"));
                }
                entity.GroupName = entity.GroupKey is null ? null : nextGroupName;
            }
        }

        if (req.SortOrder.HasValue)
        {
            entity.SortOrder = req.SortOrder.Value;
        }

        entity.UpdatedAt = timeProvider.GetUtcNow();
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Conflict(new ApiErrorResponse("label_already_exists", $"同一标签集内已存在名为 '{entity.Name}' 的标签。"));
        }

        return Ok(TaskLabelsService.ToResponse(entity, entity.LabelSet?.Name));
    }

    [HttpDelete("{id:guid}")]
    [EndpointName("deleteLabel")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var entity = await db.TaskLabels.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (entity is null)
        {
            return NotFound(new ApiErrorResponse("label_not_found", "未找到指定的标签。"));
        }

        if (!await workspaceAccess.HasWorkspaceAccessAsync(current.PrincipalId, entity.WorkspaceId, WorkspaceRole.Admin, ct))
        {
            return Forbid();
        }

        db.TaskLabels.Remove(entity);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
