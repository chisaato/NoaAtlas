using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public sealed class PermissionEvaluator(
    IssuesDbContext db,
    WorkspaceAccessService workspaceAccess,
    AuthzTelemetry telemetry) : IPermissionEvaluator
{
    public async Task<PermissionEvaluationResult> EvaluateWorkspaceAsync(
        Guid principalId,
        Guid workspaceId,
        string permissionKey,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        using var activity = AuthzTelemetry.ActivitySource.StartActivity("authz.evaluate.workspace");
        activity?.SetTag("authz.permission", permissionKey);
        var wsRole = await workspaceAccess.GetMemberRoleAsync(principalId, workspaceId, ct);
        PermissionEvaluationResult result;
        if (!wsRole.HasValue)
            result = new(false, permissionKey, PermissionDecisionSource.NotWorkspaceMember, "当前用户不是目标工作空间成员。", EffectiveWorkspaceRole: null);
        else if (PermissionCatalog.HasWorkspaceRolePermission(wsRole.Value, permissionKey))
            result = new(true, permissionKey, PermissionDecisionSource.WorkspaceRoleAllow, $"工作空间角色 {wsRole.Value} 默认授予该权限。", EffectiveWorkspaceRole: wsRole.Value);
        else
            result = new(false, permissionKey, PermissionDecisionSource.WorkspaceRoleDeny, $"工作空间角色 {wsRole.Value} 未授予该权限。", EffectiveWorkspaceRole: wsRole.Value);
        sw.Stop();
        telemetry.RecordDecision(PermissionScope.Workspace, permissionKey, result.Allowed, result.Source, principalId, workspaceId, null, sw.Elapsed.TotalMilliseconds);
        return result;
    }

    public async Task<PermissionEvaluationResult> EvaluateProjectAsync(
        Guid principalId,
        Guid projectId,
        string permissionKey,
        TaskActorContext? taskActor = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        using var activity = AuthzTelemetry.ActivitySource.StartActivity("authz.evaluate.project");
        activity?.SetTag("authz.permission", permissionKey);

        var projectMeta = await db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new ProjectRow(p.Id, p.WorkspaceId, p.OwnerPrincipalId, p.Visibility, p.Path.ToString(), p.PermissionSchemeId))
            .FirstOrDefaultAsync(ct);

        if (projectMeta is null)
        {
            sw.Stop();
            var missing = new PermissionEvaluationResult(false, permissionKey, PermissionDecisionSource.DefaultDeny, "项目不存在或不可访问。");
            telemetry.RecordDecision(PermissionScope.Project, permissionKey, false, missing.Source, principalId, null, projectId, sw.Elapsed.TotalMilliseconds);
            return missing;
        }

        var snapshot = await LoadEvaluationSnapshotAsync(principalId, [projectMeta.WorkspaceId], ct);
        var result = EvaluateSingle(snapshot, projectMeta, permissionKey, taskActor).Final;

        sw.Stop();
        telemetry.RecordDecision(PermissionScope.Project, permissionKey, result.Allowed, result.Source, principalId, projectMeta.WorkspaceId, projectMeta.Id, sw.Elapsed.TotalMilliseconds);
        return result;
    }

    public async Task<PermissionEvaluationResult> EvaluateTaskAsync(
        Guid principalId,
        TaskItem task,
        string permissionKey,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        using var activity = AuthzTelemetry.ActivitySource.StartActivity("authz.evaluate.task");
        activity?.SetTag("authz.permission", permissionKey);

        var mountedProjectIds = await db.ProjectTasks
            .AsNoTracking()
            .Where(pt => pt.TaskId == task.Id)
            .Select(pt => pt.ProjectId)
            .ToListAsync(ct);

        var candidateIds = new HashSet<Guid>(mountedProjectIds) { task.ProjectId };
        var projects = await db.Projects
            .AsNoTracking()
            .Where(p => candidateIds.Contains(p.Id))
            .Select(p => new ProjectRow(p.Id, p.WorkspaceId, p.OwnerPrincipalId, p.Visibility, p.Path.ToString(), p.PermissionSchemeId))
            .ToListAsync(ct);

        PermissionEvaluationResult finalResult;
        if (projects.Count == 0)
        {
            finalResult = new(false, permissionKey, PermissionDecisionSource.DefaultDeny, "任务关联的项目不存在。");
        }
        else
        {
            var wsIds = projects.Select(p => p.WorkspaceId).Distinct().ToList();
            var snapshot = await LoadEvaluationSnapshotAsync(principalId, wsIds, ct);
            var taskActor = new TaskActorContext(task.CreatorPrincipalId, task.AssigneePrincipalId);

            PermissionEvaluationResult? primaryDeny = null;
            PermissionEvaluationResult? allowed = null;
            foreach (var p in projects)
            {
                var evaluated = EvaluateSingle(snapshot, p, permissionKey, taskActor).Final;
                if (evaluated.Allowed)
                {
                    allowed = evaluated;
                    break;
                }
                if (p.Id == task.ProjectId)
                {
                    primaryDeny = evaluated;
                }
            }

            finalResult = allowed ?? primaryDeny ?? new(false, permissionKey, PermissionDecisionSource.DefaultDeny, "无权执行该任务操作。");
        }

        sw.Stop();
        telemetry.RecordDecision(PermissionScope.Project, permissionKey, finalResult.Allowed, finalResult.Source, principalId, task.WorkspaceId, task.ProjectId, sw.Elapsed.TotalMilliseconds);
        return finalResult;
    }

    public async Task<HashSet<Guid>> GetProjectsWithPermissionAsync(
        Guid principalId,
        string permissionKey,
        Guid? workspaceId = null,
        CancellationToken ct = default)
    {
        var wsRoles = await workspaceAccess.GetAccessibleWorkspaceRolesAsync(principalId, ct);
        if (wsRoles.Count == 0)
        {
            return [];
        }

        List<Guid> targetWsIds;
        if (workspaceId.HasValue)
        {
            if (!wsRoles.ContainsKey(workspaceId.Value))
            {
                return [];
            }
            targetWsIds = [workspaceId.Value];
        }
        else
        {
            targetWsIds = wsRoles.Keys.ToList();
        }

        var snapshot = await LoadEvaluationSnapshotAsync(principalId, targetWsIds, ct);
        var result = new HashSet<Guid>();
        foreach (var project in snapshot.Projects)
        {
            if (EvaluateSingle(snapshot, project, permissionKey, taskActor: null).Final.Allowed)
            {
                result.Add(project.Id);
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<string>> GetEffectiveWorkspacePermissionsAsync(
        Guid principalId,
        Guid workspaceId,
        CancellationToken ct = default)
    {
        var wsRole = await workspaceAccess.GetMemberRoleAsync(principalId, workspaceId, ct);
        return wsRole.HasValue ? PermissionCatalog.GetWorkspaceRolePermissions(wsRole.Value) : [];
    }

    public async Task<IReadOnlyList<string>> GetEffectiveProjectPermissionsAsync(
        Guid principalId,
        Guid projectId,
        CancellationToken ct = default)
    {
        var map = await GetEffectiveProjectPermissionsBatchAsync(principalId, [projectId], ct);
        return map.TryGetValue(projectId, out var list) ? list : [];
    }

    public async Task<Dictionary<Guid, IReadOnlyList<string>>> GetEffectiveProjectPermissionsBatchAsync(
        Guid principalId,
        IReadOnlyCollection<Guid> projectIds,
        CancellationToken ct = default)
    {
        if (projectIds.Count == 0)
        {
            return [];
        }

        var wsIds = await db.Projects
            .AsNoTracking()
            .Where(p => projectIds.Contains(p.Id))
            .Select(p => p.WorkspaceId)
            .Distinct()
            .ToListAsync(ct);

        if (wsIds.Count == 0)
        {
            return [];
        }

        var snapshot = await LoadEvaluationSnapshotAsync(principalId, wsIds, ct);
        var requested = projectIds.ToHashSet();
        var dict = new Dictionary<Guid, IReadOnlyList<string>>();

        foreach (var project in snapshot.Projects)
        {
            if (!requested.Contains(project.Id))
            {
                continue;
            }

            var perms = new List<string>();
            foreach (var def in PermissionCatalog.ProjectPermissions)
            {
                if (EvaluateSingle(snapshot, project, def.Key, taskActor: null).Final.Allowed)
                {
                    perms.Add(def.Key);
                }
            }
            dict[project.Id] = perms;
        }

        return dict;
    }

    public async Task<Dictionary<Guid, (Guid? EffectiveSchemeId, string EffectiveSchemeName)>> GetEffectiveProjectSchemesBatchAsync(
        IReadOnlyCollection<Guid> projectIds,
        CancellationToken ct = default)
    {
        if (projectIds.Count == 0)
        {
            return [];
        }

        var wsIds = await db.Projects
            .AsNoTracking()
            .Where(p => projectIds.Contains(p.Id))
            .Select(p => p.WorkspaceId)
            .Distinct()
            .ToListAsync(ct);

        if (wsIds.Count == 0)
        {
            return [];
        }

        var projects = await db.Projects
            .AsNoTracking()
            .Where(p => wsIds.Contains(p.WorkspaceId))
            .Select(p => new ProjectRow(p.Id, p.WorkspaceId, p.OwnerPrincipalId, p.Visibility, p.Path.ToString(), p.PermissionSchemeId))
            .ToListAsync(ct);

        var wsDefaultSchemes = await db.Workspaces
            .AsNoTracking()
            .Where(w => wsIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => w.DefaultPermissionSchemeId, ct);

        var schemes = await db.PermissionSchemes
            .AsNoTracking()
            .Where(s => s.WorkspaceId == null || wsIds.Contains(s.WorkspaceId.Value))
            .Select(s => new { s.Id, s.Key, s.Name, s.WorkspaceId })
            .ToListAsync(ct);

        var schemeById = schemes.ToDictionary(s => s.Id);
        var standardSchemeId = schemes
            .FirstOrDefault(s => s.WorkspaceId == null && s.Key == SystemPermissionSchemeSeeder.StandardKey)?.Id;

        var requested = projectIds.ToHashSet();
        var result = new Dictionary<Guid, (Guid?, string)>();
        foreach (var project in projects)
        {
            if (!requested.Contains(project.Id))
            {
                continue;
            }

            var resolvedId = ResolveEffectiveSchemeId(project, projects, wsDefaultSchemes, standardSchemeId);
            if (resolvedId.HasValue && schemeById.TryGetValue(resolvedId.Value, out var scheme))
            {
                result[project.Id] = (scheme.Id, scheme.Name);
            }
            else
            {
                result[project.Id] = (null, "标准团队方案");
            }
        }

        return result;
    }

    public async Task<ProjectPermissionExplainResult?> ExplainProjectPermissionsAsync(
        Guid projectId,
        Guid targetPrincipalId,
        CancellationToken ct = default)
    {
        var projectMeta = await db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new ProjectRow(p.Id, p.WorkspaceId, p.OwnerPrincipalId, p.Visibility, p.Path.ToString(), p.PermissionSchemeId))
            .FirstOrDefaultAsync(ct);

        if (projectMeta is null)
        {
            return null;
        }

        var snapshot = await LoadEvaluationSnapshotAsync(targetPrincipalId, [projectMeta.WorkspaceId], ct);
        var schemeId = ResolveEffectiveSchemeId(projectMeta, snapshot.Projects, snapshot.WorkspaceDefaultSchemes, snapshot.StandardSchemeId);
        var schemeName = schemeId.HasValue && snapshot.SchemesById.TryGetValue(schemeId.Value, out var sch) ? sch.Name : "标准团队方案";
        var effectiveRole = ComputeEffectiveRole(snapshot, projectMeta);
        var groupNames = snapshot.GroupIds
            .Select(gid => snapshot.GroupNames.TryGetValue(gid, out var name) ? name : null)
            .Where(n => !string.IsNullOrEmpty(n))
            .Cast<string>()
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        var isPrivateGuard = projectMeta.Visibility == ProjectVisibility.Private && projectMeta.OwnerPrincipalId != targetPrincipalId;
        var isOwner = projectMeta.OwnerPrincipalId == targetPrincipalId;

        var items = new List<ProjectPermissionExplainItem>(PermissionCatalog.ProjectPermissions.Count);
        foreach (var def in PermissionCatalog.ProjectPermissions)
        {
            var eval = EvaluateSingle(snapshot, projectMeta, def.Key, taskActor: null);
            var matchedGroups = snapshot.SchemeRulesByScheme
                .GetValueOrDefault(schemeId ?? Guid.Empty)?
                .Where(r => r.PermissionKey == def.Key
                    && r.SubjectType == PermissionSubjectType.Group
                    && r.SubjectPrincipalId.HasValue
                    && snapshot.GroupIds.Contains(r.SubjectPrincipalId.Value))
                .Select(r => snapshot.GroupNames.TryGetValue(r.SubjectPrincipalId!.Value, out var gn) ? gn : r.SubjectPrincipalId.Value.ToString())
                .Distinct(StringComparer.Ordinal)
                .ToList() ?? [];

            items.Add(new ProjectPermissionExplainItem(
                def.Key,
                def.Category,
                def.CategoryLabel,
                def.Label,
                def.Description,
                def.RiskLevel,
                eval.Final.Allowed,
                eval.Final.Source,
                eval.Final.Reason,
                eval.Inherited.Allowed,
                eval.Inherited.Source,
                eval.Inherited.Reason,
                eval.Override?.Effect,
                eval.Override?.Reason,
                schemeId,
                schemeName,
                effectiveRole,
                matchedGroups));
        }

        return new ProjectPermissionExplainResult(
            projectMeta.Id,
            targetPrincipalId,
            projectMeta.Visibility,
            isPrivateGuard,
            isOwner,
            schemeId,
            schemeName,
            effectiveRole,
            groupNames,
            items);
    }

    private async Task<EvaluationSnapshot> LoadEvaluationSnapshotAsync(
        Guid principalId,
        IReadOnlyCollection<Guid> workspaceIds,
        CancellationToken ct)
    {
        var expandedIds = await workspaceAccess.ExpandPrincipalGroupIdsAsync(principalId, ct);
        var groupIds = expandedIds.Where(id => id != principalId).ToHashSet();

        var groupNames = groupIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Groups
                .AsNoTracking()
                .Where(g => groupIds.Contains(g.PrincipalId))
                .ToDictionaryAsync(g => g.PrincipalId, g => g.Name, ct);

        var wsRolesList = await db.WorkspaceMembers
            .AsNoTracking()
            .Where(m => workspaceIds.Contains(m.WorkspaceId) && expandedIds.Contains(m.PrincipalId))
            .Select(m => new { m.WorkspaceId, m.Role })
            .ToListAsync(ct);

        var wsRoles = wsRolesList
            .GroupBy(m => m.WorkspaceId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.Role));

        var projects = await db.Projects
            .AsNoTracking()
            .Where(p => workspaceIds.Contains(p.WorkspaceId))
            .Select(p => new ProjectRow(p.Id, p.WorkspaceId, p.OwnerPrincipalId, p.Visibility, p.Path.ToString(), p.PermissionSchemeId))
            .ToListAsync(ct);

        var projectIds = projects.Select(p => p.Id).ToList();

        var acls = projectIds.Count == 0
            ? []
            : await db.AclEntries
                .AsNoTracking()
                .Where(a => a.ResourceType == "Project" && expandedIds.Contains(a.PrincipalId) && projectIds.Contains(a.ResourceId))
                .Select(a => new { a.ResourceId, a.Role })
                .ToListAsync(ct);

        var aclByProject = acls
            .GroupBy(a => a.ResourceId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.Role));

        var overrides = projectIds.Count == 0
            ? []
            : await db.ProjectPermissionOverrides
                .AsNoTracking()
                .Where(o => o.PrincipalId == principalId && projectIds.Contains(o.ProjectId))
                .Select(o => new OverrideRow(o.ProjectId, o.PermissionKey, o.Effect, o.Reason))
                .ToListAsync(ct);

        var overridesByProject = overrides
            .GroupBy(o => o.ProjectId)
            .ToDictionary(
                g => g.Key,
                g => g.ToDictionary(x => x.PermissionKey, x => x, StringComparer.Ordinal));

        var wsDefaultSchemes = await db.Workspaces
            .AsNoTracking()
            .Where(w => workspaceIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => w.DefaultPermissionSchemeId, ct);

        var schemes = await db.PermissionSchemes
            .AsNoTracking()
            .Include(s => s.Rules)
            .Where(s => s.WorkspaceId == null || workspaceIds.Contains(s.WorkspaceId.Value))
            .ToListAsync(ct);

        var schemesById = schemes.ToDictionary(s => s.Id);
        var schemeRulesByScheme = schemes.ToDictionary(s => s.Id, s => (IReadOnlyList<PermissionSchemeRule>)s.Rules);
        var standardSchemeId = schemes
            .FirstOrDefault(s => s.WorkspaceId == null && s.Key == SystemPermissionSchemeSeeder.StandardKey)?.Id;

        return new EvaluationSnapshot(
            principalId,
            expandedIds,
            groupIds,
            groupNames,
            wsRoles,
            projects,
            aclByProject,
            overridesByProject,
            wsDefaultSchemes,
            schemesById,
            schemeRulesByScheme,
            standardSchemeId);
    }

    private static (PermissionEvaluationResult Final, PermissionEvaluationResult Inherited, OverrideRow? Override) EvaluateSingle(
        EvaluationSnapshot snap,
        ProjectRow project,
        string permissionKey,
        TaskActorContext? taskActor)
    {
        // Gate 0: 工作区成员门槛
        if (!snap.WorkspaceRoles.TryGetValue(project.WorkspaceId, out var wsRole))
        {
            var deny = new PermissionEvaluationResult(false, permissionKey, PermissionDecisionSource.NotWorkspaceMember, "非目标工作空间成员。");
            return (deny, deny, null);
        }

        // Layer 0: Private 隐私硬护栏（不可突破）
        if (project.Visibility == ProjectVisibility.Private)
        {
            if (project.OwnerPrincipalId == snap.PrincipalId)
            {
                var allow = new PermissionEvaluationResult(true, permissionKey, PermissionDecisionSource.ProjectOwner, "项目所有者（Private 项目）。", EffectiveProjectRole: AclRole.Admin, EffectiveWorkspaceRole: wsRole);
                return (allow, allow, null);
            }
            var guardDeny = new PermissionEvaluationResult(false, permissionKey, PermissionDecisionSource.PrivateProjectGuard, "Private 项目仅对项目所有者可见，受隐私硬护栏保护。", EffectiveWorkspaceRole: wsRole);
            return (guardDeny, guardDeny, null);
        }

        // Owner 超权
        if (project.OwnerPrincipalId == snap.PrincipalId)
        {
            var ownerAllow = new PermissionEvaluationResult(true, permissionKey, PermissionDecisionSource.ProjectOwner, "项目所有者拥有全部项目权限。", EffectiveProjectRole: AclRole.Admin, EffectiveWorkspaceRole: wsRole);
            return (ownerAllow, ownerAllow, null);
        }

        // 计算参与资格与有效项目角色
        var effectiveRole = ComputeEffectiveRole(snap, project);
        if (!effectiveRole.HasValue)
        {
            var nonParticipant = new PermissionEvaluationResult(false, permissionKey, PermissionDecisionSource.DefaultDeny, "当前用户未获得该项目访问授权。", EffectiveWorkspaceRole: wsRole);
            return (nonParticipant, nonParticipant, null);
        }

        // Layer 1: 项目生效权限方案模板（Group Deny > Group Allow > TaskActor Deny > TaskActor Allow > ProjectRole Deny > ProjectRole Allow > Default Deny）
        var schemeId = ResolveEffectiveSchemeId(project, snap.Projects, snap.WorkspaceDefaultSchemes, snap.StandardSchemeId);
        var schemeName = schemeId.HasValue && snap.SchemesById.TryGetValue(schemeId.Value, out var scheme) ? scheme.Name : "标准团队方案";
        var rules = schemeId.HasValue && snap.SchemeRulesByScheme.TryGetValue(schemeId.Value, out var r) ? r : [];

        var inherited = EvaluateSchemeLayer(snap, rules, permissionKey, effectiveRole.Value, taskActor, schemeId, schemeName, wsRole);

        // Layer 2: 项目级个人显式覆盖（Specific Wins）
        OverrideRow? userOverride = null;
        if (snap.OverridesByProject.TryGetValue(project.Id, out var projectOverrides) &&
            projectOverrides.TryGetValue(permissionKey, out var found))
        {
            userOverride = found;
        }

        if (userOverride is not null)
        {
            var isAllow = userOverride.Effect == PermissionEffect.Allow;
            var reasonSuffix = string.IsNullOrWhiteSpace(userOverride.Reason) ? string.Empty : $"：{userOverride.Reason}";
            var finalOverride = new PermissionEvaluationResult(
                isAllow,
                permissionKey,
                isAllow ? PermissionDecisionSource.UserOverrideAllow : PermissionDecisionSource.UserOverrideDeny,
                isAllow ? $"个人特例覆盖 · 允许{reasonSuffix}" : $"个人特例覆盖 · 拒绝{reasonSuffix}",
                schemeId,
                schemeName,
                "UserOverride",
                effectiveRole,
                wsRole);
            return (finalOverride, inherited, userOverride);
        }

        return (inherited, inherited, null);
    }

    private static PermissionEvaluationResult EvaluateSchemeLayer(
        EvaluationSnapshot snap,
        IReadOnlyList<PermissionSchemeRule> rules,
        string permissionKey,
        AclRole effectiveRole,
        TaskActorContext? taskActor,
        Guid? schemeId,
        string schemeName,
        WorkspaceRole wsRole)
    {
        var permRules = rules.Where(r => r.PermissionKey == permissionKey).ToList();

        // 1. Group 规则（同层 Deny > Allow）
        if (snap.GroupIds.Count > 0)
        {
            var groupRules = permRules
                .Where(r => r.SubjectType == PermissionSubjectType.Group
                    && r.SubjectPrincipalId.HasValue
                    && snap.GroupIds.Contains(r.SubjectPrincipalId.Value))
                .ToList();

            var groupDeny = groupRules.FirstOrDefault(r => r.Effect == PermissionEffect.Deny);
            if (groupDeny is not null)
            {
                var gName = snap.GroupNames.GetValueOrDefault(groupDeny.SubjectPrincipalId!.Value, groupDeny.SubjectPrincipalId.Value.ToString());
                return new(false, permissionKey, PermissionDecisionSource.SchemeGroupDeny, $"方案「{schemeName}」用户组「{gName}」拒绝。", schemeId, schemeName, gName, effectiveRole, wsRole);
            }

            var groupAllow = groupRules.FirstOrDefault(r => r.Effect == PermissionEffect.Allow);
            if (groupAllow is not null)
            {
                var gName = snap.GroupNames.GetValueOrDefault(groupAllow.SubjectPrincipalId!.Value, groupAllow.SubjectPrincipalId.Value.ToString());
                return new(true, permissionKey, PermissionDecisionSource.SchemeGroupAllow, $"方案「{schemeName}」用户组「{gName}」允许。", schemeId, schemeName, gName, effectiveRole, wsRole);
            }
        }

        // 2. TaskActor 规则（Creator / Assignee）
        if (taskActor is not null)
        {
            var actorKeys = new List<string>(2);
            if (taskActor.CreatorPrincipalId == snap.PrincipalId) actorKeys.Add("Creator");
            if (taskActor.AssigneePrincipalId == snap.PrincipalId) actorKeys.Add("Assignee");

            if (actorKeys.Count > 0)
            {
                var actorRules = permRules
                    .Where(r => r.SubjectType == PermissionSubjectType.TaskActor
                        && r.SubjectKey is not null
                        && actorKeys.Contains(r.SubjectKey, StringComparer.OrdinalIgnoreCase))
                    .ToList();

                var actorDeny = actorRules.FirstOrDefault(r => r.Effect == PermissionEffect.Deny);
                if (actorDeny is not null)
                {
                    return new(false, permissionKey, PermissionDecisionSource.SchemeActorDeny, $"方案「{schemeName}」任务参与身份 {actorDeny.SubjectKey} 拒绝。", schemeId, schemeName, actorDeny.SubjectKey, effectiveRole, wsRole);
                }

                var actorAllow = actorRules.FirstOrDefault(r => r.Effect == PermissionEffect.Allow);
                if (actorAllow is not null)
                {
                    return new(true, permissionKey, PermissionDecisionSource.SchemeActorAllow, $"方案「{schemeName}」任务参与身份 {actorAllow.SubjectKey} 允许。", schemeId, schemeName, actorAllow.SubjectKey, effectiveRole, wsRole);
                }
            }
        }

        // 3. ProjectRole 规则
        var roleKey = effectiveRole.ToString();
        var roleRules = permRules
            .Where(r => r.SubjectType == PermissionSubjectType.ProjectRole
                && string.Equals(r.SubjectKey, roleKey, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (roleRules.Any(r => r.Effect == PermissionEffect.Deny))
        {
            return new(false, permissionKey, PermissionDecisionSource.SchemeRoleDeny, $"方案「{schemeName}」角色 {roleKey} 拒绝。", schemeId, schemeName, roleKey, effectiveRole, wsRole);
        }

        if (roleRules.Any(r => r.Effect == PermissionEffect.Allow))
        {
            return new(true, permissionKey, PermissionDecisionSource.SchemeRoleAllow, $"方案「{schemeName}」角色 {roleKey} 允许。", schemeId, schemeName, roleKey, effectiveRole, wsRole);
        }

        return new(false, permissionKey, PermissionDecisionSource.DefaultDeny, $"方案「{schemeName}」未授予该权限（默认拒绝）。", schemeId, schemeName, null, effectiveRole, wsRole);
    }

    private static AclRole? ComputeEffectiveRole(EvaluationSnapshot snap, ProjectRow project)
    {
        if (!snap.WorkspaceRoles.TryGetValue(project.WorkspaceId, out var wsRole))
        {
            return null;
        }

        AclRole? baseRole = project.Visibility == ProjectVisibility.Workspace
            ? wsRole switch
            {
                WorkspaceRole.Owner or WorkspaceRole.Admin => AclRole.Admin,
                WorkspaceRole.Member => AclRole.Member,
                _ => null
            }
            : null;

        AclRole? aclRole = null;
        foreach (var candidate in snap.Projects)
        {
            if (candidate.WorkspaceId != project.WorkspaceId)
            {
                continue;
            }
            if (!snap.AclByProject.TryGetValue(candidate.Id, out var entryRole))
            {
                continue;
            }
            if (project.PathStr == candidate.PathStr || project.PathStr.StartsWith(candidate.PathStr + ".", StringComparison.Ordinal))
            {
                aclRole = !aclRole.HasValue || entryRole > aclRole.Value ? entryRole : aclRole;
            }
        }

        if (!baseRole.HasValue) return aclRole;
        if (!aclRole.HasValue) return baseRole;
        return baseRole.Value >= aclRole.Value ? baseRole.Value : aclRole.Value;
    }

    private static Guid? ResolveEffectiveSchemeId(
        ProjectRow project,
        IReadOnlyList<ProjectRow> workspaceProjects,
        IReadOnlyDictionary<Guid, Guid?> workspaceDefaultSchemes,
        Guid? standardSchemeId)
    {
        if (project.PermissionSchemeId.HasValue)
        {
            return project.PermissionSchemeId;
        }

        var nearestAncestor = workspaceProjects
            .Where(p => p.WorkspaceId == project.WorkspaceId
                && p.Id != project.Id
                && p.PermissionSchemeId.HasValue
                && project.PathStr.StartsWith(p.PathStr + ".", StringComparison.Ordinal))
            .OrderByDescending(p => p.PathStr.Length)
            .FirstOrDefault();

        if (nearestAncestor?.PermissionSchemeId is { } ancestorSchemeId)
        {
            return ancestorSchemeId;
        }

        if (workspaceDefaultSchemes.TryGetValue(project.WorkspaceId, out var wsSchemeId) && wsSchemeId.HasValue)
        {
            return wsSchemeId;
        }

        return standardSchemeId;
    }

    private sealed record ProjectRow(
        Guid Id,
        Guid WorkspaceId,
        Guid OwnerPrincipalId,
        ProjectVisibility Visibility,
        string PathStr,
        Guid? PermissionSchemeId);

    private sealed record OverrideRow(
        Guid ProjectId,
        string PermissionKey,
        PermissionEffect Effect,
        string? Reason);

    private sealed record EvaluationSnapshot(
        Guid PrincipalId,
        HashSet<Guid> ExpandedPrincipalIds,
        HashSet<Guid> GroupIds,
        Dictionary<Guid, string> GroupNames,
        Dictionary<Guid, WorkspaceRole> WorkspaceRoles,
        List<ProjectRow> Projects,
        Dictionary<Guid, AclRole> AclByProject,
        Dictionary<Guid, Dictionary<string, OverrideRow>> OverridesByProject,
        Dictionary<Guid, Guid?> WorkspaceDefaultSchemes,
        Dictionary<Guid, PermissionScheme> SchemesById,
        Dictionary<Guid, IReadOnlyList<PermissionSchemeRule>> SchemeRulesByScheme,
        Guid? StandardSchemeId);
}
