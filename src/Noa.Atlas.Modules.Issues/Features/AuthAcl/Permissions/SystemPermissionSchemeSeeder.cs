using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public static class SystemPermissionSchemeSeeder
{
    public const string StandardKey = "standard";
    public const string ExternalFeedbackKey = "external-feedback";

    public static void EnsureSeeded(IssuesDbContext db, DateTimeOffset now)
    {
        EnsureScheme(
            db,
            StandardKey,
            "标准团队方案",
            "默认系统预设：与经典 Viewer / Member / Admin 角色能力完全一致。",
            isDefault: true,
            BuildStandardRules(),
            now);

        EnsureScheme(
            db,
            ExternalFeedbackKey,
            "外部反馈受限方案",
            "适合与外部访客共享项目：Viewer 可浏览、评论与上传附件；Member 禁止删除、挂载与刷新星图；任务创建者可编辑自己创建的任务。",
            isDefault: false,
            BuildExternalFeedbackRules(),
            now);
    }

    private static void EnsureScheme(
        IssuesDbContext db,
        string key,
        string name,
        string description,
        bool isDefault,
        List<(string PermissionKey, PermissionSubjectType SubjectType, string SubjectKey, PermissionEffect Effect)> desiredRules,
        DateTimeOffset now)
    {
        var scheme = db.PermissionSchemes
            .Include(s => s.Rules)
            .FirstOrDefault(s => s.WorkspaceId == null && s.Key == key);

        if (scheme is null)
        {
            scheme = new PermissionScheme
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = null,
                Key = key,
                Name = name,
                Description = description,
                IsSystem = true,
                IsDefault = isDefault,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.PermissionSchemes.Add(scheme);
        }

        var existingKeys = scheme.Rules
            .Select(r => (r.PermissionKey, r.SubjectType, r.SubjectKey ?? string.Empty))
            .ToHashSet();

        var changed = false;
        foreach (var (permKey, subjectType, subjectKey, effect) in desiredRules)
        {
            var tuple = (permKey, subjectType, subjectKey);
            if (existingKeys.Contains(tuple))
            {
                continue;
            }

            scheme.Rules.Add(new PermissionSchemeRule
            {
                Id = Guid.CreateVersion7(),
                PermissionSchemeId = scheme.Id,
                PermissionKey = permKey,
                SubjectType = subjectType,
                SubjectKey = subjectKey,
                Effect = effect
            });
            changed = true;
        }

        if (changed || db.Entry(scheme).State == EntityState.Added)
        {
            scheme.UpdatedAt = now;
            db.SaveChanges();
        }
    }

    private static List<(string, PermissionSubjectType, string, PermissionEffect)> BuildStandardRules()
    {
        var rules = new List<(string, PermissionSubjectType, string, PermissionEffect)>();
        foreach (var def in PermissionCatalog.ProjectPermissions)
        {
            foreach (var role in def.StandardProjectRoles)
            {
                rules.Add((def.Key, PermissionSubjectType.ProjectRole, role.ToString(), PermissionEffect.Allow));
            }
        }
        return rules;
    }

    private static List<(string, PermissionSubjectType, string, PermissionEffect)> BuildExternalFeedbackRules()
    {
        var rules = new List<(string, PermissionSubjectType, string, PermissionEffect)>();

        string[] viewerAllows =
        [
            AtlasPermissions.ProjectView,
            AtlasPermissions.AttachmentView,
            AtlasPermissions.StarMapView,
            AtlasPermissions.TaskComment,
            AtlasPermissions.AttachmentUpload
        ];
        foreach (var perm in viewerAllows)
        {
            rules.Add((perm, PermissionSubjectType.ProjectRole, nameof(AclRole.Viewer), PermissionEffect.Allow));
        }

        string[] memberAllows =
        [
            .. viewerAllows,
            AtlasPermissions.TaskCreate,
            AtlasPermissions.TaskEdit,
            AtlasPermissions.TaskLinksManage
        ];
        foreach (var perm in memberAllows)
        {
            rules.Add((perm, PermissionSubjectType.ProjectRole, nameof(AclRole.Member), PermissionEffect.Allow));
        }

        rules.Add((AtlasPermissions.TaskEdit, PermissionSubjectType.TaskActor, "Creator", PermissionEffect.Allow));

        foreach (var def in PermissionCatalog.ProjectPermissions)
        {
            rules.Add((def.Key, PermissionSubjectType.ProjectRole, nameof(AclRole.Admin), PermissionEffect.Allow));
        }

        return rules;
    }
}
