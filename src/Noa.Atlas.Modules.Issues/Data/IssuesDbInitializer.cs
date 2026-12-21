using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Data;

public static class IssuesDbInitializer
{
    public static void EnsureInitialized(IssuesDbContext db)
    {
        db.Database.EnsureCreated();

        if (db.Projects.Any())
        {
            return;
        }

        var project = new Project
        {
            Key = "ENG",
            Name = "核心研发",
            Description = "默认示例项目（Orchard Core ocmvc + PostgreSQL 18）",
            NextIssueNumber = 4
        };

        var issues = new List<Issue>
        {
            new()
            {
                ProjectId = project.Id,
                Identifier = "ENG-1",
                Title = "搭建前后端分离前端工程",
                Description = "接入 React / Vue SPA，并通过 /api 代理联调 Orchard Core 模块接口。",
                Status = IssueStatus.InProgress,
                Priority = IssuePriority.High,
                SortOrder = 1000
            },
            new()
            {
                ProjectId = project.Id,
                Identifier = "ENG-2",
                Title = "实现看板拖拽与状态流转",
                Description = "支持按 Status 分列，拖拽后调用 PATCH /api/issues/{id} 更新状态与 SortOrder。",
                Status = IssueStatus.Todo,
                Priority = IssuePriority.Medium,
                SortOrder = 2000
            },
            new()
            {
                ProjectId = project.Id,
                Identifier = "ENG-3",
                Title = "接入独立认证与工作空间多租户",
                Description = "基于 Orchard Core Shell 多租户或 WorkspaceId 隔离不同团队的数据。",
                Status = IssueStatus.Backlog,
                Priority = IssuePriority.Low,
                SortOrder = 3000
            }
        };

        db.Projects.Add(project);
        db.Issues.AddRange(issues);
        db.SaveChanges();
    }
}
