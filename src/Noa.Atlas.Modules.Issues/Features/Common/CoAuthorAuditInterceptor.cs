using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Common;

/// <summary>
/// EF Core 保存拦截器：统一为所有新增的 TaskActivity 自动注入当前请求的 Co-Author 归属信息，
/// 覆盖建单、编辑、状态流转、评论、子任务、项目挂载、周期变更与 DAG 依赖关联。
/// </summary>
public sealed class CoAuthorAuditInterceptor(CoAuthorContextAccessor coAuthorAccessor) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        StampAddedActivities(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        StampAddedActivities(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void StampAddedActivities(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var coAuthor = coAuthorAccessor.GetCurrent();
        if (coAuthor is not null)
        {
            foreach (var entry in context.ChangeTracker.Entries<TaskItem>())
            {
                if (entry.State != EntityState.Added)
                {
                    continue;
                }

                entry.Entity.MetadataJson = TaskMetadataHelper.EnsureCoAuthor(entry.Entity.MetadataJson, coAuthor);
            }
        }

        foreach (var entry in context.ChangeTracker.Entries<TaskActivity>())
        {
            if (entry.State != EntityState.Added)
            {
                continue;
            }

            var activity = entry.Entity;
            if (coAuthor is not null)
            {
                activity.MetadataJson = TaskMetadataHelper.EnsureCoAuthor(activity.MetadataJson, coAuthor);
            }
            else if (activity.IsAgentSummary)
            {
                activity.MetadataJson = TaskMetadataHelper.EnsureCoAuthor(
                    activity.MetadataJson,
                    new CoAuthorInfo(CoAuthorContextAccessor.DefaultAgentType, "AI"));
            }
        }
    }
}
