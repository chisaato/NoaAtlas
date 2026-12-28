using Microsoft.AspNetCore.Http;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Labels;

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

public sealed record LabelOperationResult<T>(
    int StatusCode,
    T? Value = default,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    bool IsForbidden = false)
{
    public bool Succeeded => !IsForbidden && ErrorCode is null;
    public static LabelOperationResult<T> Ok(T value, int statusCode = StatusCodes.Status200OK) => new(statusCode, value);
    public static LabelOperationResult<T> Fail(int statusCode, string code, string message) => new(statusCode, default, code, message);
    public static LabelOperationResult<T> Forbid() => new(StatusCodes.Status403Forbidden, IsForbidden: true);
}

public sealed record TaskLabelBadgeDto(
    Guid Id,
    string Name,
    string Color,
    string? GroupKey,
    string? GroupName,
    string Scope);

public sealed record TaskLabelResponse(
    Guid Id,
    Guid WorkspaceId,
    Guid? ProjectId,
    string Name,
    string Color,
    string? Description,
    string? GroupKey,
    string? GroupName,
    int SortOrder,
    string Scope,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    Guid? LabelSetId = null,
    string? LabelSetName = null);

public static class DefaultLabelSeeds
{
    public static IReadOnlyList<TaskLabel> Create(Guid workspaceId, Guid labelSetId, DateTimeOffset now) =>
    [
        Seed(workspaceId, labelSetId, "Epic", "#8b5cf6", "大型特性或跨周期目标", "type", "类型", 10, now),
        Seed(workspaceId, labelSetId, "Story", "#3b82f6", "用户故事或可独立交付的需求切片", "type", "类型", 20, now),
        Seed(workspaceId, labelSetId, "Feature", "#10b981", "新增功能与产品能力", "type", "类型", 30, now),
        Seed(workspaceId, labelSetId, "Bug", "#ef4444", "缺陷与异常修复", "type", "类型", 40, now),
        Seed(workspaceId, labelSetId, "Chore", "#64748b", "工程杂项、依赖升级与维护", "type", "类型", 50, now),
        Seed(workspaceId, labelSetId, "needs-info", "#f59e0b", "需要补充上下文或澄清需求", null, null, 110, now),
        Seed(workspaceId, labelSetId, "ready", "#14b8a6", "已分诊就绪，可直接认领执行", null, null, 120, now),
        Seed(workspaceId, labelSetId, "tech-debt", "#f97316", "技术债清理与架构重构", null, null, 130, now)
    ];

    private static TaskLabel Seed(
        Guid workspaceId,
        Guid labelSetId,
        string name,
        string color,
        string description,
        string? groupKey,
        string? groupName,
        int sortOrder,
        DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        WorkspaceId = workspaceId,
        LabelSetId = labelSetId,
        Name = name,
        Color = color,
        Description = description,
        GroupKey = groupKey,
        GroupName = groupName,
        SortOrder = sortOrder,
        CreatedAt = now,
        UpdatedAt = now
    };
}
