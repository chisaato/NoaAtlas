using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Jql;
using Noa.Atlas.Modules.Issues.Features.StarMap;
using Noa.Atlas.Modules.Issues.Features.Tasks;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Mcp;

[ApiController]
[Route("api/mcp")]
public sealed class McpController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    ProjectAccessService accessService,
    TaskIdentifierResolver resolver,
    TaskService taskService,
    TaskLinkService taskLinkService,
    StarMapConstellationService constellationService,
    JqlCompiler jqlCompiler) : ControllerBase
{
    public sealed record JsonRpcRequest(string Jsonrpc, string Method, JsonElement? Params, JsonElement? Id);

    public sealed record McpJsonRpcError(int Code, string Message);

    public sealed record McpServerInfo(string Name, string Version);

    public sealed record McpToolsCapability(bool ListChanged);

    public sealed record McpCapabilities(McpToolsCapability Tools);

    public sealed record McpToolContentItem(string Type, string Text);

    public sealed record McpToolPropertySchema(
        string Type,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Enum = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] McpToolInputSchema? Items = null);

    public sealed record McpToolInputSchema(
        string Type,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, McpToolPropertySchema>? Properties = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Required = null);

    public sealed record McpToolDefinition(
        string Name,
        string Description,
        McpToolInputSchema InputSchema);

    public sealed record McpJsonRpcResult(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProtocolVersion = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] McpCapabilities? Capabilities = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] McpServerInfo? ServerInfo = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<McpToolDefinition>? Tools = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<McpToolContentItem>? Content = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? IsError = null);

    public sealed record McpJsonRpcResponse(
        string Jsonrpc,
        JsonElement? Id,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] McpJsonRpcResult? Result = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] McpJsonRpcError? Error = null);

    private static readonly JsonSerializerOptions McpJsonOptions = CreateMcpJsonOptions();

    private static JsonSerializerOptions CreateMcpJsonOptions()
    {
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        opts.Converters.Add(new JsonStringEnumConverter());
        return opts;
    }

    [HttpPost]
    [EndpointName("handleMcpJsonRpc")]
    [ProducesResponseType<McpJsonRpcResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<McpJsonRpcResponse>> Handle([FromBody] JsonRpcRequest req, CancellationToken ct)
    {
        if (req.Method == "notifications/initialized")
        {
            return Accepted();
        }

        if (req.Method == "initialize")
        {
            return Ok(new McpJsonRpcResponse(
                "2.0",
                req.Id,
                Result: new McpJsonRpcResult(
                    ProtocolVersion: "2024-11-05",
                    Capabilities: new McpCapabilities(new McpToolsCapability(ListChanged: false)),
                    ServerInfo: new McpServerInfo("noa-atlas-mcp", "0.2.0"))));
        }

        if (req.Method == "tools/list")
        {
            return Ok(new McpJsonRpcResponse(
                "2.0",
                req.Id,
                Result: new McpJsonRpcResult(Tools: GetToolDefinitions())));
        }

        if (req.Method == "tools/call")
        {
            if (req.Params is null || !req.Params.Value.TryGetProperty("name", out var nameProp))
            {
                return Ok(ErrorResponse(req.Id, -32602, "Missing tool name"));
            }

            var toolName = nameProp.GetString() ?? string.Empty;
            var args = req.Params.Value.TryGetProperty("arguments", out var argsProp)
                ? argsProp
                : default;

            try
            {
                var payload = await ExecuteToolAsync(toolName, args, ct);
                return Ok(new McpJsonRpcResponse(
                    "2.0",
                    req.Id,
                    Result: new McpJsonRpcResult(
                        Content: [new McpToolContentItem("text", JsonSerializer.Serialize(payload, McpJsonOptions))])));
            }
            catch (Exception ex)
            {
                return Ok(new McpJsonRpcResponse(
                    "2.0",
                    req.Id,
                    Result: new McpJsonRpcResult(
                        IsError: true,
                        Content: [new McpToolContentItem("text", ex.Message)])));
            }
        }

        return Ok(ErrorResponse(req.Id, -32601, $"Method '{req.Method}' not found"));
    }

    private async Task<object> ExecuteToolAsync(string toolName, JsonElement args, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.InvalidIdentifier)
        {
            throw new InvalidOperationException("工作空间标识必须为有效的 UUID");
        }
        if (wsResult.NotFound)
        {
            throw new InvalidOperationException("未找到指定的工作空间");
        }
        if (wsResult.Forbidden)
        {
            throw new InvalidOperationException("无权限访问指定的工作空间");
        }

        Guid? currentWorkspaceId = wsResult.Workspace?.Id;
        var accessible = currentWorkspaceId.HasValue
            ? await accessService.GetAccessibleProjectIdsAsync(current.PrincipalId, AclRole.Viewer, currentWorkspaceId.Value, ct)
            : [];

        switch (toolName)
        {
            case "search_tasks":
            {
                var jql = GetString(args, "jql");
                var limit = GetInt(args, "limit") ?? 25;
                var expr = await jqlCompiler.CompileAsync(jql, current.PrincipalId, currentWorkspaceId, ct);

                var rows = await db.Tasks
                    .AsNoTracking()
                    .Where(t => accessible.Contains(t.ProjectId) || t.ProjectLinks.Any(pl => accessible.Contains(pl.ProjectId)))
                    .Where(expr)
                    .OrderBy(t => t.State!.Category)
                    .ThenBy(t => t.SortOrder)
                    .Take(Math.Clamp(limit, 1, 100))
                    .Select(t => new
                    {
                        t.Id,
                        t.Number,
                        DisplayKey = t.ShortKey ?? $"#{t.Number}",
                        t.Title,
                        Project = t.Project!.Name,
                        State = t.State!.Name,
                        Category = t.State.Category,
                        t.Priority,
                        Assignee = t.AssigneePrincipal != null ? t.AssigneePrincipal.DisplayName : null
                    })
                    .ToListAsync(ct);

                return new { count = rows.Count, tasks = rows };
            }

            case "get_ready_tasks":
            {
                var projectKey = GetString(args, "projectKey")?.ToUpperInvariant();
                var limit = GetInt(args, "limit") ?? 20;

                var blockedIds = await db.TaskLinks
                    .AsNoTracking()
                    .Where(l => l.LinkTypeDefinition!.Semantics == TaskLinkSemantics.Blocking &&
                                l.SourceTask!.State!.Category != StateCategory.Closed)
                    .Select(l => l.TargetTaskId)
                    .Distinct()
                    .ToListAsync(ct);

                var query = db.Tasks
                    .AsNoTracking()
                    .Where(t => (accessible.Contains(t.ProjectId) || t.ProjectLinks.Any(pl => accessible.Contains(pl.ProjectId))) &&
                                t.State!.Category != StateCategory.Closed &&
                                !blockedIds.Contains(t.Id));

                if (!string.IsNullOrWhiteSpace(projectKey))
                {
                    query = query.Where(t => t.Project!.KeyPrefix == projectKey);
                }

                var tasks = await query
                    .OrderByDescending(t => t.Priority)
                    .ThenBy(t => t.SortOrder)
                    .Take(Math.Clamp(limit, 1, 50))
                    .Select(t => new
                    {
                        t.Id,
                        t.Number,
                        DisplayKey = t.ShortKey ?? $"#{t.Number}",
                        t.Title,
                        Project = t.Project!.Name,
                        State = t.State!.Name,
                        Category = t.State.Category,
                        t.Priority,
                        Assignee = t.AssigneePrincipal != null ? t.AssigneePrincipal.DisplayName : null
                    })
                    .ToListAsync(ct);

                return new { count = tasks.Count, readyTasks = tasks };
            }

            case "quick_capture":
            {
                var title = GetString(args, "title") ?? throw new InvalidOperationException("title 不能为空");
                var projectKey = GetString(args, "projectKey");
                var emoji = GetString(args, "emoji");
                var desc = GetString(args, "descriptionMd");

                if (!string.IsNullOrWhiteSpace(projectKey))
                {
                    var normKey = projectKey.Trim().ToUpperInvariant();
                    var targetProjectId = await db.Projects
                        .AsNoTracking()
                        .Where(p => p.KeyPrefix == normKey && (!currentWorkspaceId.HasValue || p.WorkspaceId == currentWorkspaceId.Value))
                        .Select(p => (Guid?)p.Id)
                        .FirstOrDefaultAsync(ct)
                        ?? await db.Projects
                            .AsNoTracking()
                            .Where(p => p.KeyPrefix == normKey)
                            .Select(p => (Guid?)p.Id)
                            .FirstOrDefaultAsync(ct);

                    if (!targetProjectId.HasValue)
                    {
                        throw new InvalidOperationException("未找到目标项目");
                    }

                    if (!await accessService.HasProjectAccessAsync(current.PrincipalId, targetProjectId.Value, AclRole.Member, ct))
                    {
                        throw new InvalidOperationException("无写入权限");
                    }
                }
                else if (currentWorkspaceId.HasValue)
                {
                    var fallbackProjectId = await db.Projects
                        .AsNoTracking()
                        .Where(p => p.WorkspaceId == currentWorkspaceId.Value && p.OwnerPrincipalId == current.PrincipalId)
                        .OrderBy(p => p.IsImplicit ? 0 : 1)
                        .ThenBy(p => p.CreatedAt)
                        .Select(p => (Guid?)p.Id)
                        .FirstOrDefaultAsync(ct);

                    if (fallbackProjectId.HasValue &&
                        !await accessService.HasProjectAccessAsync(current.PrincipalId, fallbackProjectId.Value, AclRole.Member, ct))
                    {
                        throw new InvalidOperationException("无写入权限");
                    }
                }

                var created = await taskService.CreateTaskAsync(new CreateTaskInput(
                    null, projectKey, title, desc, emoji, WorkspaceId: currentWorkspaceId), current.PrincipalId, ct);

                return new
                {
                    created.Id,
                    created.Number,
                    DisplayKey = created.ShortKey ?? $"#{created.Number}",
                    created.Title
                };
            }

            case "get_task":
            {
                var idOrKey = GetString(args, "idOrKey") ?? throw new InvalidOperationException("idOrKey 不能为空");
                var task = await resolver.ResolveAsync(idOrKey, ct) ?? throw new InvalidOperationException("未找到任务");
                if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Viewer, ct))
                {
                    throw new InvalidOperationException("无权限访问该任务");
                }

                return new
                {
                    task.Id,
                    task.Number,
                    DisplayKey = task.ShortKey ?? $"#{task.Number}",
                    task.Title,
                    task.DescriptionMd,
                    State = task.State?.Name,
                    Category = task.State?.Category,
                    task.Resolution,
                    task.Priority,
                    Assignee = task.AssigneePrincipal?.DisplayName
                };
            }

            case "split_task":
            {
                var parentRef = GetString(args, "parentIdOrKey") ?? throw new InvalidOperationException("parentIdOrKey 不能为空");
                var parent = await resolver.ResolveAsync(parentRef, ct) ?? throw new InvalidOperationException("未找到父任务");
                if (!await accessService.HasTaskAccessAsync(current.PrincipalId, parent, AclRole.Member, ct))
                {
                    throw new InvalidOperationException("无写入权限");
                }

                var chain = GetBool(args, "chainSequential") ?? false;
                if (!args.TryGetProperty("subtasks", out var subsProp) || subsProp.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidOperationException("subtasks 必须是数组");
                }

                var createdList = new List<object>();
                Guid? prevId = null;
                foreach (var item in subsProp.EnumerateArray())
                {
                    var title = GetString(item, "title") ?? throw new InvalidOperationException("子任务 title 不能为空");
                    var desc = GetString(item, "descriptionMd");
                    var child = await taskService.CreateTaskAsync(new CreateTaskInput(
                        parent.ProjectId,
                        null,
                        title,
                        desc,
                        ParentTaskId: parent.Id), current.PrincipalId, ct);

                    if (chain && prevId.HasValue)
                    {
                        await taskLinkService.AddLinkAsync(prevId.Value, child.Id, TaskLinkType.Blocks, current.PrincipalId, ct);
                    }

                    prevId = child.Id;
                    createdList.Add(new { child.Id, child.Number, DisplayKey = child.ShortKey ?? $"#{child.Number}", child.Title });
                }

                return new { parent = parent.ShortKey ?? $"#{parent.Number}", created = createdList };
            }

            case "link_tasks":
            {
                var srcRef = GetString(args, "sourceIdOrKey") ?? throw new InvalidOperationException("sourceIdOrKey 不能为空");
                var dstRef = GetString(args, "targetIdOrKey") ?? throw new InvalidOperationException("targetIdOrKey 不能为空");
                var linkTypeKey = GetString(args, "linkTypeKey");
                var ltStr = GetString(args, "linkType");
                TaskLinkType? legacyType = null;
                if (!string.IsNullOrWhiteSpace(ltStr))
                {
                    if (!Enum.TryParse<TaskLinkType>(ltStr, true, out var parsed))
                    {
                        throw new InvalidOperationException($"无效的 linkType '{ltStr}'，可选值: Blocks, RelatesTo, Duplicates");
                    }
                    legacyType = parsed;
                }
                else if (string.IsNullOrWhiteSpace(linkTypeKey))
                {
                    legacyType = TaskLinkType.Blocks;
                }

                var dirStr = GetString(args, "direction");
                var direction = TaskLinkDirection.Outward;
                if (!string.IsNullOrWhiteSpace(dirStr))
                {
                    if (!Enum.TryParse<TaskLinkDirection>(dirStr, true, out var parsedDir))
                    {
                        throw new InvalidOperationException($"无效的 direction '{dirStr}'，可选值: Outward, Inward, Symmetric");
                    }
                    direction = parsedDir;
                }

                var src = await resolver.ResolveAsync(srcRef, ct) ?? throw new InvalidOperationException("未找到源任务");
                var dst = await resolver.ResolveAsync(dstRef, ct) ?? throw new InvalidOperationException("未找到目标任务");

                if (!await accessService.HasTaskAccessAsync(current.PrincipalId, src, AclRole.Member, ct) ||
                    !await accessService.HasTaskAccessAsync(current.PrincipalId, dst, AclRole.Member, ct))
                {
                    throw new InvalidOperationException("无权限关联该任务");
                }

                var (ok, error, created) = await taskLinkService.AddLinkAsync(
                    src.Id,
                    dst.Id,
                    linkTypeKey,
                    legacyType,
                    direction,
                    current.PrincipalId,
                    ct);
                if (!ok || created is null)
                {
                    throw new InvalidOperationException(error);
                }

                var effectiveDirection = created.Semantics == TaskLinkSemantics.Symmetric
                    ? TaskLinkDirection.Symmetric
                    : created.SourceTaskId == src.Id
                        ? TaskLinkDirection.Outward
                        : TaskLinkDirection.Inward;

                return new
                {
                    linked = true,
                    source = created.SourceTaskId == src.Id ? src.ShortKey ?? $"#{src.Number}" : dst.ShortKey ?? $"#{dst.Number}",
                    target = created.TargetTaskId == dst.Id ? dst.ShortKey ?? $"#{dst.Number}" : src.ShortKey ?? $"#{src.Number}",
                    linkType = created.LinkType,
                    linkTypeKey = created.LinkTypeKey,
                    semantics = created.Semantics,
                    direction = effectiveDirection,
                    outwardLabel = created.OutwardLabel,
                    inwardLabel = created.InwardLabel
                };
            }

            case "claim_task":
            {
                var idOrKey = GetString(args, "idOrKey") ?? throw new InvalidOperationException("idOrKey 不能为空");
                var moveToActive = GetBool(args, "moveToActive") ?? true;
                var task = await resolver.ResolveAsync(idOrKey, ct) ?? throw new InvalidOperationException("未找到任务");
                if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct))
                {
                    throw new InvalidOperationException("无权限认领");
                }

                var (ok, err, updated) = await taskService.UpdateTaskAsync(task, new UpdateTaskInput(
                    AssigneePrincipalId: current.PrincipalId,
                    TargetCategory: moveToActive ? StateCategory.Active : null), current.PrincipalId, ct);

                if (!ok || updated is null)
                {
                    throw new InvalidOperationException(err);
                }

                return new { claimed = true, DisplayKey = updated.ShortKey ?? $"#{updated.Number}", Assignee = current.DisplayName };
            }

            case "transition_task":
            {
                var idOrKey = GetString(args, "idOrKey") ?? throw new InvalidOperationException("idOrKey 不能为空");
                var catStr = GetString(args, "category") ?? throw new InvalidOperationException("category 不能为空 (Open/Active/Closed)");
                if (!Enum.TryParse<StateCategory>(catStr, true, out var cat))
                {
                    throw new InvalidOperationException("category 仅支持 Open / Active / Closed");
                }

                TaskResolution? res = null;
                var resStr = GetString(args, "resolution");
                if (!string.IsNullOrWhiteSpace(resStr) && Enum.TryParse<TaskResolution>(resStr, true, out var parsedRes))
                {
                    res = parsedRes;
                }

                var summary = GetString(args, "summaryComment");
                var task = await resolver.ResolveAsync(idOrKey, ct) ?? throw new InvalidOperationException("未找到任务");
                if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct))
                {
                    throw new InvalidOperationException("无权限流转该任务");
                }

                var (ok, err, updated) = await taskService.UpdateTaskAsync(task, new UpdateTaskInput(
                    TargetCategory: cat,
                    Resolution: res,
                    SummaryComment: summary,
                    IsAgentSummary: current.Kind == PrincipalKind.Agent), current.PrincipalId, ct);

                if (!ok || updated is null)
                {
                    throw new InvalidOperationException(err);
                }

                return new { transitioned = true, DisplayKey = updated.ShortKey ?? $"#{updated.Number}", Category = cat, updated.Resolution };
            }

            case "get_constellation":
            {
                var rootRef = GetString(args, "rootTask");
                Guid? rootId = null;
                if (!string.IsNullOrWhiteSpace(rootRef))
                {
                    rootId = (await resolver.ResolveAsync(rootRef, ct))?.Id;
                }
                return await constellationService.BuildConstellationAsync(accessible, null, null, rootId, ct);
            }

            default:
                throw new InvalidOperationException($"未知 MCP 工具 '{toolName}'");
        }
    }

    private static McpToolDefinition[] GetToolDefinitions() =>
    [
        Tool("search_tasks", "按 JQL 查询任务（支持 AND/OR/NOT, isReady(), inSubtree(), currentUser(), currentCycle() 等）", new McpToolInputSchema(
            "object",
            new Dictionary<string, McpToolPropertySchema>
            {
                ["jql"] = new("string", Description: "JQL 查询表达式，例如 category != Closed AND isReady()"),
                ["limit"] = new("integer")
            })),
        Tool("get_ready_tasks", "仅获取所有前置 BLOCKS 依赖已解除的可执行任务，防止上下文膨胀", new McpToolInputSchema(
            "object",
            new Dictionary<string, McpToolPropertySchema>
            {
                ["projectKey"] = new("string"),
                ["limit"] = new("integer")
            })),
        Tool("quick_capture", "快速录入一条任务或速记（默认落入个人隐性项目）", new McpToolInputSchema(
            "object",
            new Dictionary<string, McpToolPropertySchema>
            {
                ["title"] = new("string"),
                ["projectKey"] = new("string"),
                ["emoji"] = new("string"),
                ["descriptionMd"] = new("string")
            },
            Required: ["title"])),
        Tool("get_task", "按 #数字ID、短 ID（含历史别名）或 UUID 查询任务详情", new McpToolInputSchema(
            "object",
            new Dictionary<string, McpToolPropertySchema>
            {
                ["idOrKey"] = new("string")
            },
            Required: ["idOrKey"])),
        Tool("split_task", "将任务拆解为多个 WBS 子任务，并可选按顺序串接 BLOCKS 依赖", new McpToolInputSchema(
            "object",
            new Dictionary<string, McpToolPropertySchema>
            {
                ["parentIdOrKey"] = new("string"),
                ["chainSequential"] = new("boolean"),
                ["subtasks"] = new(
                    "array",
                    Items: new McpToolInputSchema(
                        "object",
                        new Dictionary<string, McpToolPropertySchema>
                        {
                            ["title"] = new("string"),
                            ["descriptionMd"] = new("string")
                        },
                        Required: ["title"]))
            },
            Required: ["parentIdOrKey", "subtasks"])),
        Tool("link_tasks", "建立任务关联关系（支持可扩展 linkTypeKey 与 Outward/Inward 方向，或兼容旧 linkType），写入前自动防成环", new McpToolInputSchema(
            "object",
            new Dictionary<string, McpToolPropertySchema>
            {
                ["sourceIdOrKey"] = new("string"),
                ["targetIdOrKey"] = new("string"),
                ["linkType"] = new("string", Enum: ["Blocks", "RelatesTo", "Duplicates"]),
                ["linkTypeKey"] = new("string"),
                ["direction"] = new("string", Enum: ["Outward", "Inward", "Symmetric"])
            },
            Required: ["sourceIdOrKey", "targetIdOrKey"])),
        Tool("claim_task", "将任务原子认领给当前调用方并可选切至 Active", new McpToolInputSchema(
            "object",
            new Dictionary<string, McpToolPropertySchema>
            {
                ["idOrKey"] = new("string"),
                ["moveToActive"] = new("boolean")
            },
            Required: ["idOrKey"])),
        Tool("transition_task", "流转任务状态（Open/Active/Closed）与完结原因，并写入产出摘要", new McpToolInputSchema(
            "object",
            new Dictionary<string, McpToolPropertySchema>
            {
                ["idOrKey"] = new("string"),
                ["category"] = new("string", Enum: ["Open", "Active", "Closed"]),
                ["resolution"] = new("string", Enum: ["None", "Completed", "Canceled", "NotPlanned", "Duplicate"]),
                ["summaryComment"] = new("string")
            },
            Required: ["idOrKey", "category"])),
        Tool("get_constellation", "获取任务依赖星图（节点、进度与拓扑边）", new McpToolInputSchema(
            "object",
            new Dictionary<string, McpToolPropertySchema>
            {
                ["rootTask"] = new("string")
            }))
    ];

    private static McpToolDefinition Tool(string name, string description, McpToolInputSchema inputSchema) =>
        new(name, description, inputSchema);

    private static McpJsonRpcResponse ErrorResponse(JsonElement? id, int code, string message) =>
        new("2.0", id, Error: new McpJsonRpcError(code, message));

    private static string? GetString(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;

    private static int? GetInt(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var p) && p.TryGetInt32(out var v)
            ? v
            : null;

    private static bool? GetBool(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var p) && (p.ValueKind is JsonValueKind.True or JsonValueKind.False)
            ? p.GetBoolean()
            : null;
}
