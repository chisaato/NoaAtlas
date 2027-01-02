using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Labels;
using Noa.Atlas.Modules.Issues.Features.StarMap;

namespace Noa.Atlas.Modules.Issues.Data;

public static class IssuesDbInitializer
{
    public static void EnsureInitialized(
        IssuesDbContext db,
        bool seedDevAgentToken = false,
        bool seedDemoData = true)
    {
        db.Database.Migrate();

        // 1. 三套内置可复用工作流预设（所有环境均初始化）
        if (!db.Workflows.Any())
        {
            var wfTodoSeed = new Workflow
            {
                Key = "todo",
                Name = "极简二态（ToDo）",
                Description = "个人杂事与速记默认方案：仅「未完成 / 已完成」开关两态。",
                StrictTransitions = false,
                IsSystem = true,
                States =
                [
                    new WorkflowState { Id = Guid.CreateVersion7(), Name = "未完成", Category = StateCategory.Open, Color = "#64748b", SortOrder = 10, IsDefault = true },
                    new WorkflowState { Id = Guid.CreateVersion7(), Name = "已完成", Category = StateCategory.Closed, Color = "#10b981", SortOrder = 20, IsDefault = true }
                ]
            };

            var wfSimpleSeed = new Workflow
            {
                Key = "simple",
                Name = "标准三态（Simple）",
                Description = "通用默认方案：待办 → 进行中 → 已结束。",
                StrictTransitions = false,
                IsSystem = true,
                States =
                [
                    new WorkflowState { Id = Guid.CreateVersion7(), Name = "待办", Category = StateCategory.Open, Color = "#3b82f6", SortOrder = 10, IsDefault = true },
                    new WorkflowState { Id = Guid.CreateVersion7(), Name = "进行中", Category = StateCategory.Active, Color = "#f59e0b", SortOrder = 20, IsDefault = true },
                    new WorkflowState { Id = Guid.CreateVersion7(), Name = "已结束", Category = StateCategory.Closed, Color = "#10b981", SortOrder = 30, IsDefault = true }
                ]
            };

            var wfEngineeringSeed = new Workflow
            {
                Key = "engineering",
                Name = "研发多态（Engineering）",
                Description = "研发项目可选方案：待办 → 开发中 → 评审中 → 已结束。",
                StrictTransitions = false,
                IsSystem = true,
                States =
                [
                    new WorkflowState { Id = Guid.CreateVersion7(), Name = "待办", Category = StateCategory.Open, Color = "#3b82f6", SortOrder = 10, IsDefault = true },
                    new WorkflowState { Id = Guid.CreateVersion7(), Name = "开发中", Category = StateCategory.Active, Color = "#f59e0b", SortOrder = 20, IsDefault = true },
                    new WorkflowState { Id = Guid.CreateVersion7(), Name = "评审中", Category = StateCategory.Active, Color = "#8b5cf6", SortOrder = 30, IsDefault = false },
                    new WorkflowState { Id = Guid.CreateVersion7(), Name = "已结束", Category = StateCategory.Closed, Color = "#10b981", SortOrder = 40, IsDefault = true }
                ]
            };

            db.Workflows.AddRange(wfTodoSeed, wfSimpleSeed, wfEngineeringSeed);
            db.SaveChanges();
        }

        // 1.2 系统内置研发五态模板（dev，启用严格流转，含正向与合理退回边；空库与存量库均幂等播种）
        if (!db.Workflows.Any(w => w.WorkspaceId == null && w.Key == "dev"))
        {
            var devTodo = new WorkflowState { Id = Guid.CreateVersion7(), Name = "待办", Category = StateCategory.Open, Color = "#3b82f6", SortOrder = 10, IsDefault = true };
            var devInProgress = new WorkflowState { Id = Guid.CreateVersion7(), Name = "开发中", Category = StateCategory.Active, Color = "#f59e0b", SortOrder = 20, IsDefault = true };
            var devReview = new WorkflowState { Id = Guid.CreateVersion7(), Name = "评审中", Category = StateCategory.Active, Color = "#8b5cf6", SortOrder = 30, IsDefault = false };
            var devTesting = new WorkflowState { Id = Guid.CreateVersion7(), Name = "测试中", Category = StateCategory.Active, Color = "#06b6d4", SortOrder = 40, IsDefault = false };
            var devDone = new WorkflowState { Id = Guid.CreateVersion7(), Name = "已完成", Category = StateCategory.Closed, Color = "#10b981", SortOrder = 50, IsDefault = true };

            var wfDevSeed = new Workflow
            {
                Id = Guid.CreateVersion7(),
                Key = "dev",
                Name = "研发五态（Dev）",
                Description = "标准研发严格流转模板：待办 → 开发中 → 评审中 → 测试中 → 已完成（含打回路径）。",
                StrictTransitions = true,
                IsSystem = true,
                States = [devTodo, devInProgress, devReview, devTesting, devDone],
                Transitions =
                [
                    new WorkflowTransition { Id = Guid.CreateVersion7(), FromStateId = devTodo.Id, ToStateId = devInProgress.Id, Name = "开始开发" },
                    new WorkflowTransition { Id = Guid.CreateVersion7(), FromStateId = devInProgress.Id, ToStateId = devReview.Id, Name = "提交评审" },
                    new WorkflowTransition { Id = Guid.CreateVersion7(), FromStateId = devInProgress.Id, ToStateId = devTodo.Id, Name = "退回待办" },
                    new WorkflowTransition { Id = Guid.CreateVersion7(), FromStateId = devReview.Id, ToStateId = devTesting.Id, Name = "评审通过" },
                    new WorkflowTransition { Id = Guid.CreateVersion7(), FromStateId = devReview.Id, ToStateId = devInProgress.Id, Name = "评审打回" },
                    new WorkflowTransition { Id = Guid.CreateVersion7(), FromStateId = devTesting.Id, ToStateId = devDone.Id, Name = "验收通过" },
                    new WorkflowTransition { Id = Guid.CreateVersion7(), FromStateId = devTesting.Id, ToStateId = devInProgress.Id, Name = "测试打回" },
                    new WorkflowTransition { Id = Guid.CreateVersion7(), FromStateId = devDone.Id, ToStateId = devTodo.Id, Name = "重新打开" },
                    new WorkflowTransition { Id = Guid.CreateVersion7(), FromStateId = devDone.Id, ToStateId = devInProgress.Id, Name = "重新开发" }
                ]
            };

            db.Workflows.Add(wfDevSeed);
            db.SaveChanges();
        }

        // 1.5 默认任务关联类型（所有环境均初始化）
        if (!db.TaskLinkTypes.Any())
        {
            db.TaskLinkTypes.AddRange(TaskLinkTypesService.CreateDefaultSeedDefinitions());
            db.SaveChanges();
        }

        // 1.6 为所有已有工作空间幂等补齐默认标签集与种子标签
        var now = DateTimeOffset.UtcNow;
        SystemPermissionSchemeSeeder.EnsureSeeded(db, now);
        var existingWorkspaceIds = db.Workspaces.AsNoTracking().Select(w => w.Id).ToList();
        var seededExistingLabels = false;
        foreach (var wsId in existingWorkspaceIds)
        {
            if (!db.LabelSets.AsNoTracking().Any(ls => ls.WorkspaceId == wsId && ls.IsDefault))
            {
                LabelSetService.EnsureDefaultLabelSetSync(db, wsId, now);
                seededExistingLabels = true;
            }
        }
        if (seededExistingLabels)
        {
            db.SaveChanges();
        }

        if (!seedDemoData)
        {
            return;
        }

        if (db.Principals.Any(p => p.Id == HttpCurrentPrincipalAccessor.DefaultOwnerPrincipalId))
        {
            return;
        }

        var wfTodo = db.Workflows
            .Include(w => w.States)
            .First(w => w.WorkspaceId == null && w.Key == "todo");
        var wfEngineering = db.Workflows
            .Include(w => w.States)
            .First(w => w.WorkspaceId == null && w.Key == "engineering");

        var todoOpenId = wfTodo.States.First(s => s.Category == StateCategory.Open).Id;
        var todoClosedId = wfTodo.States.First(s => s.Category == StateCategory.Closed).Id;
        var engOpenId = wfEngineering.States.First(s => s.Category == StateCategory.Open).Id;
        var engDevId = wfEngineering.States.First(s => s.Category == StateCategory.Active && s.IsDefault).Id;
        var engReviewId = wfEngineering.States.First(s => s.Category == StateCategory.Active && !s.IsDefault).Id;
        var engClosedId = wfEngineering.States.First(s => s.Category == StateCategory.Closed).Id;

        // 2. 示例主体（默认人类所有者 + 协同 Agent + 协作示例成员）
        var owner = new Principal
        {
            Id = HttpCurrentPrincipalAccessor.DefaultOwnerPrincipalId,
            Type = PrincipalType.User,
            DisplayName = "gzzchh",
            UserProfile = new UserProfile
            {
                Username = "gzzchh",
                Email = "gzzchh@noa.local",
                Kind = PrincipalKind.Human
            }
        };

        var agent = new Principal
        {
            Id = HttpCurrentPrincipalAccessor.DefaultAgentPrincipalId,
            Type = PrincipalType.User,
            DisplayName = "Noa Agent",
            UserProfile = new UserProfile
            {
                Username = "noa-agent",
                Email = "noa-agent@noa.local",
                Kind = PrincipalKind.Agent
            }
        };

        var alice = new Principal
        {
            Id = HttpCurrentPrincipalAccessor.CollaboratorAlicePrincipalId,
            Type = PrincipalType.User,
            DisplayName = "Alice",
            UserProfile = new UserProfile
            {
                Username = "alice",
                Email = "alice@noa.local",
                Kind = PrincipalKind.Human
            }
        };

        db.Principals.AddRange(owner, agent, alice);

        // 2.5 默认工作空间及成员关系（若已存在则复用）
        var defaultWorkspace = db.Workspaces.OrderBy(w => w.CreatedAt).FirstOrDefault();
        if (defaultWorkspace is null)
        {
            defaultWorkspace = new Workspace
            {
                Id = Guid.CreateVersion7(),
                Name = "Default Workspace",
                Description = "默认工作空间",
                OwnerPrincipalId = owner.Id
            };
            db.Workspaces.Add(defaultWorkspace);
        }

        TaskLabelsService.EnsureDefaultWorkspaceLabelsSync(db, defaultWorkspace.Id, DateTimeOffset.UtcNow);

        db.WorkspaceMembers.AddRange(
            new WorkspaceMember { WorkspaceId = defaultWorkspace.Id, PrincipalId = owner.Id, Role = WorkspaceRole.Owner, IsDefault = true },
            new WorkspaceMember { WorkspaceId = defaultWorkspace.Id, PrincipalId = agent.Id, Role = WorkspaceRole.Member, IsDefault = true },
            new WorkspaceMember { WorkspaceId = defaultWorkspace.Id, PrincipalId = alice.Id, Role = WorkspaceRole.Member, IsDefault = true }
        );

        // 仅在 Development 且显式开启 DevMock 时写入默认 Agent Token
        if (seedDevAgentToken)
        {
            db.ApiTokens.Add(new ApiToken
            {
                PrincipalId = agent.Id,
                Name = "Local Dev Agent Token",
                TokenHash = HttpCurrentPrincipalAccessor.HashToken("noa_dev_agent_token"),
                TokenPrefix = "noa_dev_agen"
            });
        }

        // 3. 项目树（含个人隐性项目 + 多层嵌套工程项目）
        var lifeId = Guid.CreateVersion7();
        var lifeProject = new Project
        {
            Id = lifeId,
            WorkspaceId = defaultWorkspace.Id,
            Path = new LTree(Project.ToLTreeLabel(lifeId)),
            Name = "生活杂事",
            Description = "默认个人隐性速记项目：无前缀，使用全局 #数字编号与极简二态。",
            KeyPrefix = null,
            WorkflowId = wfTodo.Id,
            IsImplicit = true,
            Visibility = ProjectVisibility.Private,
            OwnerPrincipalId = owner.Id,
            SeqCounter = 2
        };

        var noteId = Guid.CreateVersion7();
        var noteProject = new Project
        {
            Id = noteId,
            WorkspaceId = defaultWorkspace.Id,
            Path = new LTree(Project.ToLTreeLabel(noteId)),
            Name = "开发速记",
            Description = "随手记下的技术灵感与待核查事项。",
            KeyPrefix = "NOTE",
            WorkflowId = wfTodo.Id,
            IsImplicit = true,
            Visibility = ProjectVisibility.Private,
            OwnerPrincipalId = owner.Id,
            SeqCounter = 1
        };

        var atlasRootId = Guid.CreateVersion7();
        var atlasRoot = new Project
        {
            Id = atlasRootId,
            WorkspaceId = defaultWorkspace.Id,
            Path = new LTree(Project.ToLTreeLabel(atlasRootId)),
            Name = "NoaAtlas 核心",
            Description = "主工作台与跨仓库调度平台（已授权 Agent 协同）。",
            KeyPrefix = "ATLAS",
            WorkflowId = wfEngineering.Id,
            IsImplicit = false,
            Visibility = ProjectVisibility.Shared,
            OwnerPrincipalId = owner.Id,
            SeqCounter = 3
        };

        var coreChildId = Guid.CreateVersion7();
        var coreChild = new Project
        {
            Id = coreChildId,
            WorkspaceId = defaultWorkspace.Id,
            ParentId = atlasRootId,
            Path = new LTree($"{Project.ToLTreeLabel(atlasRootId)}.{Project.ToLTreeLabel(coreChildId)}"),
            Name = "后端引擎",
            Description = "Orchard Core ocmvc + PostgreSQL 18 + JQL/MCP。",
            KeyPrefix = "CORE",
            WorkflowId = null, // 沿 ltree 继承父项目工作流
            IsImplicit = false,
            Visibility = ProjectVisibility.Shared,
            OwnerPrincipalId = owner.Id,
            SeqCounter = 2
        };

        var webChildId = Guid.CreateVersion7();
        var webChild = new Project
        {
            Id = webChildId,
            WorkspaceId = defaultWorkspace.Id,
            ParentId = atlasRootId,
            Path = new LTree($"{Project.ToLTreeLabel(atlasRootId)}.{Project.ToLTreeLabel(webChildId)}"),
            Name = "Nuxt 工作台",
            Description = "继承 ATLAS 前缀与工作流方案，负责星图、泳道与 Live Markdown。",
            KeyPrefix = null, // 继承父级 ATLAS 编号池
            WorkflowId = null,
            IsImplicit = false,
            Visibility = ProjectVisibility.Shared,
            OwnerPrincipalId = owner.Id
        };

        db.Projects.AddRange(lifeProject, noteProject, atlasRoot, coreChild, webChild);

        // 仅将 NoaAtlas 核心（及其子项目）共享给 Agent 与 Alice；个人隐性项目完全私有不可见
        db.AclEntries.AddRange(
            new AclEntry { PrincipalId = agent.Id, ResourceType = "Project", ResourceId = atlasRootId, Role = AclRole.Member },
            new AclEntry { PrincipalId = alice.Id, ResourceType = "Project", ResourceId = atlasRootId, Role = AclRole.Member }
        );

        // 4. 全局跨项目 Cycle
        var cycle = new Cycle
        {
            WorkspaceId = defaultWorkspace.Id,
            OwnerPrincipalId = owner.Id,
            Name = "W52 跨项目冲刺",
            Goal = "跑通 Phase 1 数据基石、星图可视化与速记列表",
            StartsAt = DateTimeOffset.UtcNow.AddDays(-1),
            EndsAt = DateTimeOffset.UtcNow.AddDays(6),
            IsActive = true
        };
        db.Cycles.Add(cycle);

        // 5. 示例任务（涵盖无前缀杂事、子项目共享编号、WBS 拆解与星图 DAG 阻塞）
        var tLife1 = new TaskItem
        {
            WorkspaceId = defaultWorkspace.Id,
            ProjectId = lifeId,
            NamespaceProjectId = lifeId,
            SeqNum = 1,
            ShortKey = null,
            StateId = todoOpenId,
            Title = "续订家里宽带与检查 NAS 备份状态",
            Emoji = "🏠",
            Priority = TaskPriority.Low,
            SortOrder = 1000,
            CreatorPrincipalId = owner.Id
        };

        var tLife2 = new TaskItem
        {
            WorkspaceId = defaultWorkspace.Id,
            ProjectId = lifeId,
            NamespaceProjectId = lifeId,
            SeqNum = 2,
            ShortKey = null,
            StateId = todoClosedId,
            Resolution = TaskResolution.Completed,
            Title = "买新的 USB-C 桌面扩展坞",
            Emoji = "🔌",
            Priority = TaskPriority.None,
            SortOrder = 2000,
            CreatorPrincipalId = owner.Id,
            ClosedAt = DateTimeOffset.UtcNow.AddHours(-4)
        };

        var tNote1 = new TaskItem
        {
            WorkspaceId = defaultWorkspace.Id,
            ProjectId = noteId,
            NamespaceProjectId = noteId,
            SeqNum = 1,
            ShortKey = "NOTE-1",
            StateId = todoOpenId,
            Title = "调研 GitHub Commit 自动识别 #数字ID 联动方案",
            Emoji = "💡",
            DescriptionMd = "参考关联规则：\n- 支持 `#42` 与 `CORE-1` 两种写法\n- 变更前缀后保留别名跳转",
            Priority = TaskPriority.Medium,
            SortOrder = 1000,
            CreatorPrincipalId = owner.Id
        };

        var tAtlasRoot = new TaskItem
        {
            WorkspaceId = defaultWorkspace.Id,
            ProjectId = atlasRootId,
            NamespaceProjectId = atlasRootId,
            SeqNum = 1,
            ShortKey = "ATLAS-1",
            StateId = engDevId,
            Title = "完成多维视图与星图闭环",
            DescriptionMd = "## 目标\n让 **清单 / 看板 / 泳道 / 星图** 共用同一数据源实时切换。\n\n- [x] PG18 Schema 与迁移\n- [ ] Nuxt 4 桌面工作台与移动端速记",
            Priority = TaskPriority.Urgent,
            SortOrder = 1000,
            AssigneePrincipalId = owner.Id,
            CreatorPrincipalId = owner.Id
        };

        var tCore1 = new TaskItem
        {
            WorkspaceId = defaultWorkspace.Id,
            ProjectId = coreChildId,
            NamespaceProjectId = coreChildId,
            SeqNum = 1,
            ShortKey = "CORE-1",
            ParentTaskId = tAtlasRoot.Id,
            StateId = engClosedId,
            Resolution = TaskResolution.Completed,
            Title = "落地 ltree 项目树、原子发号与 DAG 防环",
            Priority = TaskPriority.High,
            SortOrder = 1000,
            AssigneePrincipalId = agent.Id,
            CreatorPrincipalId = owner.Id,
            ClosedAt = DateTimeOffset.UtcNow.AddHours(-1)
        };

        var tCore2 = new TaskItem
        {
            WorkspaceId = defaultWorkspace.Id,
            ProjectId = coreChildId,
            NamespaceProjectId = coreChildId,
            SeqNum = 2,
            ShortKey = "CORE-2",
            ParentTaskId = tAtlasRoot.Id,
            StateId = engReviewId,
            Title = "打通 JQL 表达式树编译器与 MCP Server",
            DescriptionMd = "支持 `NOT`、`isReady()` 与 `inSubtree()`，并为 Agent 提供焦点接口。",
            Priority = TaskPriority.High,
            SortOrder = 2000,
            AssigneePrincipalId = agent.Id,
            CreatorPrincipalId = owner.Id
        };

        var tWeb1 = new TaskItem
        {
            WorkspaceId = defaultWorkspace.Id,
            ProjectId = webChildId,
            NamespaceProjectId = atlasRootId,
            SeqNum = 2,
            ShortKey = "ATLAS-2",
            ParentTaskId = tAtlasRoot.Id,
            StateId = engOpenId,
            Title = "构建 Nuxt 4 星图 SVG 视图与 Live Markdown 编辑器",
            DescriptionMd = "桌面端展示节点进度与阻塞链路；移动端只保留速记与素净列表。",
            Priority = TaskPriority.High,
            SortOrder = 3000,
            AssigneePrincipalId = owner.Id,
            CreatorPrincipalId = owner.Id
        };

        var tWeb2 = new TaskItem
        {
            WorkspaceId = defaultWorkspace.Id,
            ProjectId = webChildId,
            NamespaceProjectId = atlasRootId,
            SeqNum = 3,
            ShortKey = "ATLAS-3",
            ParentTaskId = tAtlasRoot.Id,
            StateId = engOpenId,
            Title = "实现泳道 / 看板 / 清单正交切换",
            Priority = TaskPriority.Medium,
            SortOrder = 4000,
            AssigneePrincipalId = alice.Id,
            CreatorPrincipalId = owner.Id
        };

        db.Tasks.AddRange(tLife1, tLife2, tNote1, tAtlasRoot, tCore1, tCore2, tWeb1, tWeb2);

        // DAG 依赖：CORE-1 -> CORE-2 -> ATLAS-2 -> ATLAS-3
        var blocksTypeId = db.TaskLinkTypes.Where(x => x.Key == "blocks").Select(x => x.Id).First();
        var relatesTypeId = db.TaskLinkTypes.Where(x => x.Key == "relates_to").Select(x => x.Id).First();
        db.TaskLinks.AddRange(
            new TaskLink { SourceTaskId = tCore1.Id, TargetTaskId = tCore2.Id, LinkTypeDefinitionId = blocksTypeId, LinkType = TaskLinkType.Blocks },
            new TaskLink { SourceTaskId = tCore2.Id, TargetTaskId = tWeb1.Id, LinkTypeDefinitionId = blocksTypeId, LinkType = TaskLinkType.Blocks },
            new TaskLink { SourceTaskId = tWeb1.Id, TargetTaskId = tWeb2.Id, LinkTypeDefinitionId = blocksTypeId, LinkType = TaskLinkType.Blocks },
            new TaskLink { SourceTaskId = tNote1.Id, TargetTaskId = tCore2.Id, LinkTypeDefinitionId = relatesTypeId, LinkType = TaskLinkType.RelatesTo }
        );

        // 将跨项目的任务拉入同一个全局 Cycle
        db.CycleTasks.AddRange(
            new CycleTask { CycleId = cycle.Id, TaskId = tNote1.Id, SortOrder = 1000 },
            new CycleTask { CycleId = cycle.Id, TaskId = tAtlasRoot.Id, SortOrder = 2000 },
            new CycleTask { CycleId = cycle.Id, TaskId = tCore2.Id, SortOrder = 3000 },
            new CycleTask { CycleId = cycle.Id, TaskId = tWeb1.Id, SortOrder = 4000 },
            new CycleTask { CycleId = cycle.Id, TaskId = tWeb2.Id, SortOrder = 5000 }
        );

        // 6. 不预设默认 Saved Views：视图过滤器应由用户按需自行创建

        db.SaveChanges();
    }
}
