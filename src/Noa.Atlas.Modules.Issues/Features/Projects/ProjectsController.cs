using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Labels;
using Noa.Atlas.Modules.Issues.Features.Workflows;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Projects;

[ApiController]
[Route("api/projects")]
public sealed class ProjectsController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    WorkspaceAccessService workspaceAccess,
    ProjectAccessService accessService,
    ProjectsService projectsService,
    WorkflowService workflowService,
    LabelSetService labelSetService,
    ProjectTemplateMigrationService migrationService) : ControllerBase
{
    public sealed record CreateProjectRequest(
        string Name,
        string? KeyPrefix,
        string? Description,
        Guid? ParentId,
        Guid? WorkflowId,
        bool IsImplicit = false,
        ProjectVisibility Visibility = ProjectVisibility.Private,
        Guid? LabelSetId = null,
        string? AgentInstructions = null);

    public sealed record UpdateProjectRequest(
        string? Name,
        string? Description,
        string? KeyPrefix,
        bool ClearKeyPrefix = false,
        bool? IsImplicit = null,
        ProjectVisibility? Visibility = null,
        Guid? WorkflowId = null,
        bool ClearWorkflowId = false,
        string? AgentInstructions = null,
        bool ClearAgentInstructions = false);

    public sealed record UpsertAclRequest(Guid PrincipalId, AclRole Role);

    public sealed record ProjectAclItemResponse(
        Guid Id,
        Guid PrincipalId,
        string DisplayName,
        PrincipalKind? Kind,
        AclRole Role,
        DateTimeOffset CreatedAt);

    public sealed record ProjectAclUpsertResponse(
        Guid Id,
        Guid PrincipalId,
        Guid ResourceId,
        AclRole Role);

    public sealed record ProjectWorkflowStateResponse(
        Guid Id,
        string Name,
        StateCategory Category,
        string Color,
        int SortOrder,
        bool IsDefault);

    public sealed record ProjectWorkflowSummaryResponse(
        Guid Id,
        string Key,
        string Name,
        bool StrictTransitions,
        IReadOnlyList<ProjectWorkflowStateResponse> States);

    public sealed record ProjectResponse(
        Guid Id,
        Guid WorkspaceId,
        Guid? ParentId,
        string Path,
        string Name,
        string? Description,
        string? KeyPrefix,
        string? EffectivePrefix,
        Guid? NamespaceProjectId,
        int SeqCounter,
        Guid? WorkflowId,
        ProjectWorkflowSummaryResponse EffectiveWorkflow,
        bool IsImplicit,
        ProjectVisibility Visibility,
        Guid OwnerPrincipalId,
        int TaskCount,
        DateTimeOffset CreatedAt,
        Guid? LabelSetId = null,
        Guid? EffectiveWorkflowId = null,
        Guid? EffectiveLabelSetId = null,
        string? AgentInstructions = null,
        string? EffectiveAgentInstructions = null,
        bool IsStarred = false);

    [HttpGet]
    [EndpointName("listProjects")]
    [ProducesResponseType(typeof(IReadOnlyList<ProjectResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ProjectResponse>>> List(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Ok(Array.Empty<ProjectResponse>());
        }

        var accessibleIds = await accessService.GetAccessibleProjectIdsAsync(
            current.PrincipalId, AclRole.Viewer, wsResult.Workspace.Id, ct);

        var projects = await db.Projects
            .AsNoTracking()
            .Where(p => accessibleIds.Contains(p.Id))
            .OrderBy(p => p.IsImplicit ? 0 : 1)
            .ThenBy(p => p.Path)
            .ThenBy(p => p.CreatedAt)
            .Select(p => new
            {
                p.Id,
                p.WorkspaceId,
                p.ParentId,
                Path = p.Path.ToString(),
                p.Name,
                p.Description,
                p.AgentInstructions,
                p.KeyPrefix,
                p.SeqCounter,
                p.WorkflowId,
                p.LabelSetId,
                p.IsImplicit,
                p.Visibility,
                p.OwnerPrincipalId,
                p.CreatedAt,
                OwnedTaskCount = p.OwnedTasks.Count,
                MountedTaskCount = p.MountedTasks.Count
            })
            .ToListAsync(ct);

        var projectIds = projects.Select(p => p.Id).ToList();
        var workflowsByProject = await workflowService.ResolveProjectWorkflowsForWorkspaceAsync(
            wsResult.Workspace.Id, projectIds, ct);
        var labelSetsByProject = await labelSetService.ResolveProjectLabelSetIdsForWorkspaceAsync(
            wsResult.Workspace.Id, projectIds, ct);
        var instructionsByProject = await projectsService.ResolveEffectiveAgentInstructionsForWorkspaceAsync(
            wsResult.Workspace.Id, projectIds, ct);
        var starredIds = await db.ProjectStars
            .AsNoTracking()
            .Where(s => s.PrincipalId == current.PrincipalId && projectIds.Contains(s.ProjectId))
            .Select(s => s.ProjectId)
            .ToHashSetAsync(ct);

        var result = new List<ProjectResponse>(projects.Count);
        foreach (var p in projects)
        {
            var effectiveNs = await projectsService.ResolveNamespaceAsync(p.Id, ct);
            var wf = workflowsByProject[p.Id];
            var effectiveLabelSetId = labelSetsByProject.GetValueOrDefault(p.Id);
            var effectiveAgentInstructions = instructionsByProject.GetValueOrDefault(p.Id);
            result.Add(new ProjectResponse(
                p.Id,
                p.WorkspaceId,
                p.ParentId,
                p.Path,
                p.Name,
                p.Description,
                p.KeyPrefix,
                effectiveNs.KeyPrefix,
                effectiveNs.NamespaceProjectId,
                p.SeqCounter,
                p.WorkflowId,
                new ProjectWorkflowSummaryResponse(
                    wf.Id,
                    wf.Key,
                    wf.Name,
                    wf.StrictTransitions,
                    wf.States.OrderBy(s => s.SortOrder)
                        .Select(s => new ProjectWorkflowStateResponse(
                            s.Id,
                            s.Name,
                            s.Category,
                            s.Color,
                            s.SortOrder,
                            s.IsDefault))
                        .ToList()),
                p.IsImplicit,
                p.Visibility,
                p.OwnerPrincipalId,
                p.OwnedTaskCount + p.MountedTaskCount,
                p.CreatedAt,
                p.LabelSetId,
                wf.Id,
                effectiveLabelSetId,
                p.AgentInstructions,
                effectiveAgentInstructions,
                starredIds.Contains(p.Id)));
        }

        return Ok(result);
    }

    [HttpPost]
    [EndpointName("createProject")]
    [ProducesResponseType(typeof(ProjectResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProjectResponse>> Create([FromBody] CreateProjectRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "项目名称不能为空。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);

        Guid targetWorkspaceId;
        string? parentPath = null;
        if (req.ParentId.HasValue)
        {
            var parent = await db.Projects
                .AsNoTracking()
                .Where(p => p.Id == req.ParentId.Value)
                .Select(p => new { p.Id, p.WorkspaceId, Path = p.Path.ToString() })
                .FirstOrDefaultAsync(ct);

            if (parent is null)
            {
                return NotFound(new ApiErrorResponse("parent_project_not_found", "未找到指定的父级项目。"));
            }

            var canAccessParent = await accessService.HasProjectAccessAsync(
                current.PrincipalId, req.ParentId.Value, AclRole.Member, ct);
            if (!canAccessParent)
            {
                return Forbid();
            }

            // 如果显式指定了其他 Workspace，校验子项目与父项目必须同属一个 Workspace
            var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
            if (wsResult.ExplicitRequested)
            {
                if (wsResult.ToErrorActionResult(this) is { } wsError)
                {
                    return wsError;
                }
                if (wsResult.Workspace!.Id != parent.WorkspaceId)
                {
                    return BadRequest(new ApiErrorResponse("cross_workspace_parent", "子项目必须与父项目属于同一个工作空间。"));
                }
            }

            targetWorkspaceId = parent.WorkspaceId;
            parentPath = parent.Path;
        }
        else
        {
            var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
            if (wsResult.ToErrorActionResult(this) is { } wsError)
            {
                return wsError;
            }
            if (wsResult.Workspace is null || wsResult.Role is null)
            {
                return Forbid();
            }

            // Guest 不可创建顶层项目
            if (wsResult.Role.Value < WorkspaceRole.Member)
            {
                return Forbid();
            }

            targetWorkspaceId = wsResult.Workspace.Id;
        }

        string? normalizedPrefix = null;
        if (!string.IsNullOrWhiteSpace(req.KeyPrefix))
        {
            normalizedPrefix = req.KeyPrefix.Trim().ToUpperInvariant();
            if (await db.Projects.AnyAsync(p => p.WorkspaceId == targetWorkspaceId && p.KeyPrefix == normalizedPrefix, ct))
            {
                return Conflict(new ApiErrorResponse("key_prefix_conflict", $"当前工作空间内项目前缀 '{normalizedPrefix}' 已被占用。"));
            }
        }

        Guid? workflowId = req.WorkflowId;
        if (workflowId.HasValue &&
            !await db.Workflows.AnyAsync(w => w.Id == workflowId.Value && (w.WorkspaceId == null || w.WorkspaceId == targetWorkspaceId), ct))
        {
            return BadRequest(new ApiErrorResponse("workflow_not_found", "指定的工作流方案不存在。"));
        }

        Guid? labelSetId = req.LabelSetId;
        if (labelSetId.HasValue && !await db.LabelSets.AnyAsync(ls => ls.Id == labelSetId.Value && ls.WorkspaceId == targetWorkspaceId, ct))
        {
            return BadRequest(new ApiErrorResponse("label_set_not_found", "指定的标签集模板不存在。"));
        }

        var (instrOk, normalizedInstructions, instrError) = ProjectsService.NormalizeAgentInstructions(req.AgentInstructions);
        if (!instrOk)
        {
            return BadRequest(new ApiErrorResponse("invalid_agent_instructions", instrError!));
        }

        var projectId = Guid.CreateVersion7();
        var pathStr = ProjectsService.BuildPathString(parentPath, projectId);

        var project = new Project
        {
            Id = projectId,
            WorkspaceId = targetWorkspaceId,
            ParentId = req.ParentId,
            Path = new LTree(pathStr),
            Name = req.Name.Trim(),
            Description = req.Description?.Trim(),
            AgentInstructions = normalizedInstructions,
            KeyPrefix = normalizedPrefix,
            WorkflowId = workflowId,
            LabelSetId = labelSetId,
            IsImplicit = req.IsImplicit,
            Visibility = req.Visibility,
            OwnerPrincipalId = current.PrincipalId
        };

        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);

        return Created($"/api/projects/{project.Id}", await BuildProjectItemAsync(project.Id, current.PrincipalId, ct));
    }

    [HttpPatch("{id:guid}")]
    [EndpointName("updateProject")]
    [ProducesResponseType(typeof(ProjectResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProjectResponse>> Update(Guid id, [FromBody] UpdateProjectRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        if (!await accessService.HasProjectAccessAsync(current.PrincipalId, id, AclRole.Admin, ct))
        {
            return Forbid();
        }

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
        {
            return NotFound();
        }

        if (!string.IsNullOrWhiteSpace(req.Name))
        {
            project.Name = req.Name.Trim();
        }

        if (req.Description is not null)
        {
            project.Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
        }

        if (req.ClearAgentInstructions)
        {
            project.AgentInstructions = null;
        }
        else if (req.AgentInstructions is not null)
        {
            var (instrOk, normalizedInstructions, instrError) = ProjectsService.NormalizeAgentInstructions(req.AgentInstructions);
            if (!instrOk)
            {
                return BadRequest(new ApiErrorResponse("invalid_agent_instructions", instrError!));
            }
            project.AgentInstructions = normalizedInstructions;
        }

        if (req.IsImplicit.HasValue)
        {
            project.IsImplicit = req.IsImplicit.Value;
        }

        if (req.Visibility.HasValue)
        {
            project.Visibility = req.Visibility.Value;
        }

        if (req.ClearWorkflowId || (req.WorkflowId.HasValue && req.WorkflowId != project.WorkflowId))
        {
            var nextWorkflowId = req.ClearWorkflowId ? null : req.WorkflowId;
            if (nextWorkflowId.HasValue &&
                !await db.Workflows.AnyAsync(w => w.Id == nextWorkflowId.Value && (w.WorkspaceId == null || w.WorkspaceId == project.WorkspaceId), ct))
            {
                return BadRequest(new ApiErrorResponse("workflow_not_found", "指定的工作流方案不存在。"));
            }

            if (await migrationService.HasWorkflowMigrationImpactAsync(project.Id, nextWorkflowId, ct))
            {
                return Conflict(new ApiErrorResponse(
                    "workflow_migration_required",
                    "该项目（或继承其工作流的子项目）存在受影响的任务，请通过工作流迁移接口完成状态映射后再切换。"));
            }

            project.WorkflowId = nextWorkflowId;
        }

        if (req.ClearKeyPrefix)
        {
            if (!string.IsNullOrWhiteSpace(project.KeyPrefix))
            {
                // 清除前缀时同样将本命名空间下既有任务的旧短 ID 写入历史别名表，保证原链接不 404
                var existingTasks = await db.Tasks
                    .Where(t => t.NamespaceProjectId == id && t.ShortKey != null)
                    .ToListAsync(ct);

                foreach (var task in existingTasks)
                {
                    var oldKey = task.ShortKey!;
                    if (!await db.TaskKeyAliases.AnyAsync(a => a.WorkspaceId == project.WorkspaceId && a.OldKey == oldKey, ct))
                    {
                        db.TaskKeyAliases.Add(new TaskKeyAlias { WorkspaceId = project.WorkspaceId, OldKey = oldKey, TaskId = task.Id });
                    }

                    task.ShortKey = null;
                }
            }

            project.KeyPrefix = null;
        }
        else if (!string.IsNullOrWhiteSpace(req.KeyPrefix))
        {
            var newPrefix = req.KeyPrefix.Trim().ToUpperInvariant();
            if (!string.Equals(project.KeyPrefix, newPrefix, StringComparison.Ordinal))
            {
                if (await db.Projects.AnyAsync(p => p.WorkspaceId == project.WorkspaceId && p.KeyPrefix == newPrefix && p.Id != id, ct))
                {
                    return Conflict(new ApiErrorResponse("key_prefix_conflict", $"当前工作空间内项目前缀 '{newPrefix}' 已被占用。"));
                }

                // 前缀变更时，将本命名空间下既有任务的旧短 ID 写入历史别名表，保证原链接不 404
                var existingTasks = await db.Tasks
                    .Where(t => t.NamespaceProjectId == id && t.ShortKey != null)
                    .ToListAsync(ct);

                foreach (var task in existingTasks)
                {
                    var oldKey = task.ShortKey!;
                    var nextKey = $"{newPrefix}-{task.SeqNum}";
                    if (!await db.TaskKeyAliases.AnyAsync(a => a.WorkspaceId == project.WorkspaceId && a.OldKey == oldKey, ct))
                    {
                        db.TaskKeyAliases.Add(new TaskKeyAlias { WorkspaceId = project.WorkspaceId, OldKey = oldKey, TaskId = task.Id });
                    }
                    task.ShortKey = nextKey;
                }

                project.KeyPrefix = newPrefix;
            }
        }

        await db.SaveChangesAsync(ct);

        return Ok(await BuildProjectItemAsync(project.Id, current.PrincipalId, ct));
    }

    [HttpGet("{id:guid}/acl")]
    [EndpointName("listProjectAcl")]
    [ProducesResponseType<IReadOnlyList<ProjectAclItemResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<ProjectAclItemResponse>>> ListAcl(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        if (!await accessService.HasProjectAccessAsync(current.PrincipalId, id, AclRole.Viewer, ct))
        {
            return Forbid();
        }

        var entries = await db.AclEntries
            .AsNoTracking()
            .Include(a => a.Principal)
                .ThenInclude(p => p!.UserProfile)
            .Where(a => a.ResourceType == "Project" && a.ResourceId == id)
            .OrderBy(a => a.CreatedAt)
            .Select(a => new ProjectAclItemResponse(
                a.Id,
                a.PrincipalId,
                a.Principal!.DisplayName,
                a.Principal.UserProfile != null ? a.Principal.UserProfile.Kind : null,
                a.Role,
                a.CreatedAt))
            .ToListAsync(ct);

        return Ok(entries);
    }

    [HttpPut("{id:guid}/acl")]
    [EndpointName("upsertProjectAcl")]
    [ProducesResponseType<ProjectAclUpsertResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectAclUpsertResponse>> UpsertAcl(Guid id, [FromBody] UpsertAclRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
        {
            return NotFound(new ApiErrorResponse("project_not_found", "未找到指定的项目。"));
        }

        if (!await accessService.HasProjectAccessAsync(current.PrincipalId, id, AclRole.Admin, ct))
        {
            return Forbid();
        }

        if (!await db.Principals.AnyAsync(p => p.Id == req.PrincipalId, ct))
        {
            return NotFound(new ApiErrorResponse("principal_not_found", "未找到授权主体。"));
        }

        if (!await workspaceAccess.HasWorkspaceAccessAsync(req.PrincipalId, project.WorkspaceId, WorkspaceRole.Guest, ct))
        {
            return BadRequest(new ApiErrorResponse("principal_not_in_workspace", "目标主体尚未加入该项目所属的工作空间。"));
        }

        var entry = await db.AclEntries
            .FirstOrDefaultAsync(a => a.ResourceType == "Project" && a.ResourceId == id && a.PrincipalId == req.PrincipalId, ct);

        if (entry is null)
        {
            entry = new AclEntry
            {
                PrincipalId = req.PrincipalId,
                ResourceType = "Project",
                ResourceId = id,
                Role = req.Role
            };
            db.AclEntries.Add(entry);
        }
        else
        {
            entry.Role = req.Role;
        }

        if (project.Visibility == ProjectVisibility.Private)
        {
            project.Visibility = ProjectVisibility.Shared;
        }

        await db.SaveChangesAsync(ct);
        return Ok(new ProjectAclUpsertResponse(entry.Id, entry.PrincipalId, entry.ResourceId, entry.Role));
    }

    [HttpDelete("{id:guid}/acl/{principalId:guid}")]
    [EndpointName("deleteProjectAcl")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteAcl(Guid id, Guid principalId, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        if (!await accessService.HasProjectAccessAsync(current.PrincipalId, id, AclRole.Admin, ct))
        {
            return Forbid();
        }

        var entry = await db.AclEntries
            .FirstOrDefaultAsync(a => a.ResourceType == "Project" && a.ResourceId == id && a.PrincipalId == principalId, ct);

        if (entry is null)
        {
            return NotFound();
        }

        db.AclEntries.Remove(entry);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/workflow-migration-preview")]
    [EndpointName("previewProjectWorkflowMigration")]
    [ProducesResponseType<ProjectWorkflowMigrationPreviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectWorkflowMigrationPreviewResponse>> PreviewWorkflowMigration(
        Guid id,
        [FromQuery] Guid? targetWorkflowId = null,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        if (!await accessService.HasProjectAccessAsync(current.PrincipalId, id, AclRole.Admin, ct))
        {
            return Forbid();
        }

        var result = await migrationService.PreviewWorkflowMigrationAsync(id, targetWorkflowId, ct);
        return result.Succeeded
            ? Ok(result.Value)
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    [HttpPost("{id:guid}/workflow")]
    [EndpointName("applyProjectWorkflow")]
    [ProducesResponseType<ProjectResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectResponse>> ApplyWorkflow(
        Guid id,
        [FromBody] ApplyProjectWorkflowRequest req,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        if (!await accessService.HasProjectAccessAsync(current.PrincipalId, id, AclRole.Admin, ct))
        {
            return Forbid();
        }

        var result = await migrationService.ApplyWorkflowAsync(id, req, ct);
        if (!result.Succeeded)
        {
            return StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
        }

        return Ok(await BuildProjectItemAsync(id, current.PrincipalId, ct));
    }

    [HttpGet("{id:guid}/label-set-migration-preview")]
    [EndpointName("previewProjectLabelSetMigration")]
    [ProducesResponseType<ProjectLabelSetMigrationPreviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectLabelSetMigrationPreviewResponse>> PreviewLabelSetMigration(
        Guid id,
        [FromQuery] Guid? targetLabelSetId = null,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        if (!await accessService.HasProjectAccessAsync(current.PrincipalId, id, AclRole.Admin, ct))
        {
            return Forbid();
        }

        var result = await migrationService.PreviewLabelSetMigrationAsync(id, targetLabelSetId, ct);
        return result.Succeeded
            ? Ok(result.Value)
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    [HttpPost("{id:guid}/label-set")]
    [EndpointName("applyProjectLabelSet")]
    [ProducesResponseType<ProjectResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectResponse>> ApplyLabelSet(
        Guid id,
        [FromBody] ApplyProjectLabelSetRequest req,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        if (!await accessService.HasProjectAccessAsync(current.PrincipalId, id, AclRole.Admin, ct))
        {
            return Forbid();
        }

        var result = await migrationService.ApplyLabelSetAsync(id, req, ct);
        if (!result.Succeeded)
        {
            return StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
        }

        return Ok(await BuildProjectItemAsync(id, current.PrincipalId, ct));
    }

    // 构造与 List 返回结构一致的完整项目对象，供 Create / Update 复用
    private async Task<ProjectResponse> BuildProjectItemAsync(Guid projectId, Guid actorPrincipalId, CancellationToken ct)
    {
        var p = await db.Projects
            .AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => new
            {
                x.Id,
                x.WorkspaceId,
                x.ParentId,
                Path = x.Path.ToString(),
                x.Name,
                x.Description,
                x.AgentInstructions,
                x.KeyPrefix,
                x.SeqCounter,
                x.WorkflowId,
                x.LabelSetId,
                x.IsImplicit,
                x.Visibility,
                x.OwnerPrincipalId,
                x.CreatedAt,
                OwnedTaskCount = x.OwnedTasks.Count,
                MountedTaskCount = x.MountedTasks.Count
            })
            .FirstAsync(ct);

        var effectiveNs = await projectsService.ResolveNamespaceAsync(p.Id, ct);
        var wf = await workflowService.ResolveProjectWorkflowAsync(p.Id, ct);
        var effectiveLabelSet = await labelSetService.ResolveProjectLabelSetAsync(p.Id, ct);
        var effectiveAgentInstructions = await projectsService.ResolveEffectiveAgentInstructionsAsync(p.WorkspaceId, p.Path, ct);
        var isStarred = await db.ProjectStars
            .AsNoTracking()
            .AnyAsync(s => s.PrincipalId == actorPrincipalId && s.ProjectId == p.Id, ct);

        return new ProjectResponse(
            p.Id,
            p.WorkspaceId,
            p.ParentId,
            p.Path,
            p.Name,
            p.Description,
            p.KeyPrefix,
            effectiveNs.KeyPrefix,
            effectiveNs.NamespaceProjectId,
            p.SeqCounter,
            p.WorkflowId,
            new ProjectWorkflowSummaryResponse(
                wf.Id,
                wf.Key,
                wf.Name,
                wf.StrictTransitions,
                wf.States.OrderBy(s => s.SortOrder)
                    .Select(s => new ProjectWorkflowStateResponse(
                        s.Id,
                        s.Name,
                        s.Category,
                        s.Color,
                        s.SortOrder,
                        s.IsDefault))
                    .ToList()),
            p.IsImplicit,
            p.Visibility,
            p.OwnerPrincipalId,
            p.OwnedTaskCount + p.MountedTaskCount,
            p.CreatedAt,
            p.LabelSetId,
            wf.Id,
            effectiveLabelSet?.Id,
            p.AgentInstructions,
            effectiveAgentInstructions,
            isStarred);
    }
}
