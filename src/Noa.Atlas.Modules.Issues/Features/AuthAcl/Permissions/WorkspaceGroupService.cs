using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public sealed class WorkspaceGroupService(
    IssuesDbContext db,
    AuthzAuditWriter auditWriter,
    TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<WorkspaceGroupResponse>> ListAsync(Guid workspaceId, CancellationToken ct = default)
    {
        var groups = await db.Groups
            .AsNoTracking()
            .Where(g => g.WorkspaceId == workspaceId)
            .OrderBy(g => g.Name)
            .ToListAsync(ct);

        if (groups.Count == 0)
        {
            return [];
        }

        var groupIds = groups.Select(g => g.PrincipalId).ToList();
        var memberships = await db.GroupMembers
            .AsNoTracking()
            .Include(m => m.Member)
                .ThenInclude(p => p!.UserProfile)
            .Where(m => groupIds.Contains(m.GroupId))
            .OrderBy(m => m.MemberId)
            .ToListAsync(ct);

        var membersByGroup = memberships
            .GroupBy(m => m.GroupId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(m => new WorkspaceGroupMemberResponse(
                    m.MemberId,
                    m.Member?.DisplayName ?? m.MemberId.ToString(),
                    m.Member?.UserProfile?.Username,
                    m.Member?.UserProfile?.Kind,
                    m.Member?.UserProfile?.AvatarUrl,
                    m.Role)).ToList());

        return groups.Select(g =>
        {
            var members = membersByGroup.GetValueOrDefault(g.PrincipalId) ?? [];
            return new WorkspaceGroupResponse(
                g.PrincipalId,
                workspaceId,
                g.Name,
                g.Description,
                members.Count,
                g.CreatedAt,
                members);
        }).ToList();
    }

    public async Task<RbacOperationResult<WorkspaceGroupResponse>> CreateAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        CreateWorkspaceGroupRequest req,
        CancellationToken ct = default)
    {
        var name = req.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            return RbacOperationResult<WorkspaceGroupResponse>.Fail(400, "invalid_request", "用户组名称不能为空。");
        }

        var normalized = name.ToLowerInvariant();
        var exists = await db.Groups
            .AsNoTracking()
            .AnyAsync(g => g.WorkspaceId == workspaceId && g.Name.ToLower() == normalized, ct);
        if (exists)
        {
            return RbacOperationResult<WorkspaceGroupResponse>.Fail(409, "group_name_conflict", $"用户组名称「{name}」已存在。");
        }

        var memberIds = (req.MemberPrincipalIds ?? []).Distinct().ToList();
        if (memberIds.Count > 0)
        {
            var validation = await ValidateGroupMembersAsync(workspaceId, memberIds, ct);
            if (!validation.Succeeded)
            {
                return RbacOperationResult<WorkspaceGroupResponse>.Fail(validation.StatusCode, validation.ErrorCode!, validation.ErrorMessage!);
            }
        }

        var now = timeProvider.GetUtcNow();
        var groupId = Guid.CreateVersion7();
        var principal = new Principal
        {
            Id = groupId,
            Type = PrincipalType.Group,
            DisplayName = name,
            CreatedAt = now,
            GroupProfile = new GroupProfile
            {
                PrincipalId = groupId,
                WorkspaceId = workspaceId,
                Name = name,
                Description = NormalizeOptional(req.Description),
                CreatedAt = now
            }
        };

        db.Principals.Add(principal);
        foreach (var mid in memberIds)
        {
            db.GroupMembers.Add(new GroupMember
            {
                GroupId = groupId,
                MemberId = mid,
                Role = "MEMBER"
            });
        }

        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            workspaceId,
            actorPrincipalId,
            "WorkspaceGroup",
            groupId,
            "group.created",
            new { Name = name, MemberCount = memberIds.Count },
            ct);

        var created = (await ListAsync(workspaceId, ct)).First(g => g.Id == groupId);
        return RbacOperationResult<WorkspaceGroupResponse>.Created(created);
    }

    public async Task<RbacOperationResult<WorkspaceGroupResponse>> UpdateAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        Guid groupId,
        UpdateWorkspaceGroupRequest req,
        CancellationToken ct = default)
    {
        var group = await db.Groups
            .Include(g => g.Principal)
            .FirstOrDefaultAsync(g => g.PrincipalId == groupId && g.WorkspaceId == workspaceId, ct);
        if (group is null)
        {
            return RbacOperationResult<WorkspaceGroupResponse>.Fail(404, "group_not_found", "未找到指定的用户组。");
        }

        if (req.Name is not null)
        {
            var name = req.Name.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                return RbacOperationResult<WorkspaceGroupResponse>.Fail(400, "invalid_request", "用户组名称不能为空。");
            }
            var normalized = name.ToLowerInvariant();
            var conflict = await db.Groups
                .AsNoTracking()
                .AnyAsync(g => g.WorkspaceId == workspaceId && g.PrincipalId != groupId && g.Name.ToLower() == normalized, ct);
            if (conflict)
            {
                return RbacOperationResult<WorkspaceGroupResponse>.Fail(409, "group_name_conflict", $"用户组名称「{name}」已存在。");
            }
            group.Name = name;
            if (group.Principal is not null)
            {
                group.Principal.DisplayName = name;
            }
        }

        if (req.Description is not null)
        {
            group.Description = NormalizeOptional(req.Description);
        }

        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            workspaceId,
            actorPrincipalId,
            "WorkspaceGroup",
            groupId,
            "group.updated",
            new { group.Name },
            ct);

        var updated = (await ListAsync(workspaceId, ct)).First(g => g.Id == groupId);
        return RbacOperationResult<WorkspaceGroupResponse>.Ok(updated);
    }

    public async Task<RbacOperationResult<bool>> DeleteAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        Guid groupId,
        CancellationToken ct = default)
    {
        var group = await db.Groups
            .Include(g => g.Principal)
            .FirstOrDefaultAsync(g => g.PrincipalId == groupId && g.WorkspaceId == workspaceId, ct);
        if (group is null)
        {
            return RbacOperationResult<bool>.Fail(404, "group_not_found", "未找到指定的用户组。");
        }

        var groupName = group.Name;
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var staleAcls = await db.AclEntries
            .Where(a => a.ResourceType == "Project" && a.PrincipalId == groupId)
            .ToListAsync(ct);
        if (staleAcls.Count > 0) db.AclEntries.RemoveRange(staleAcls);

        var staleRules = await db.PermissionSchemeRules
            .Where(r => r.SubjectType == PermissionSubjectType.Group && r.SubjectPrincipalId == groupId)
            .ToListAsync(ct);
        if (staleRules.Count > 0) db.PermissionSchemeRules.RemoveRange(staleRules);

        var staleMembers = await db.GroupMembers
            .Where(m => m.GroupId == groupId)
            .ToListAsync(ct);
        if (staleMembers.Count > 0) db.GroupMembers.RemoveRange(staleMembers);

        db.Groups.Remove(group);
        if (group.Principal is not null)
        {
            db.Principals.Remove(group.Principal);
        }

        await db.SaveChangesAsync(ct);
        await auditWriter.RecordAsync(
            workspaceId,
            actorPrincipalId,
            "WorkspaceGroup",
            groupId,
            "group.deleted",
            new { Name = groupName },
            ct);
        await tx.CommitAsync(ct);

        return RbacOperationResult<bool>.Ok(true);
    }

    public async Task<RbacOperationResult<WorkspaceGroupResponse>> AddMemberAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        Guid groupId,
        Guid principalId,
        CancellationToken ct = default)
    {
        var groupExists = await db.Groups
            .AsNoTracking()
            .AnyAsync(g => g.PrincipalId == groupId && g.WorkspaceId == workspaceId, ct);
        if (!groupExists)
        {
            return RbacOperationResult<WorkspaceGroupResponse>.Fail(404, "group_not_found", "未找到指定的用户组。");
        }

        var validation = await ValidateGroupMembersAsync(workspaceId, [principalId], ct);
        if (!validation.Succeeded)
        {
            return RbacOperationResult<WorkspaceGroupResponse>.Fail(validation.StatusCode, validation.ErrorCode!, validation.ErrorMessage!);
        }

        var exists = await db.GroupMembers.AnyAsync(m => m.GroupId == groupId && m.MemberId == principalId, ct);
        if (!exists)
        {
            db.GroupMembers.Add(new GroupMember
            {
                GroupId = groupId,
                MemberId = principalId,
                Role = "MEMBER"
            });
            await db.SaveChangesAsync(ct);

            await auditWriter.RecordAsync(
                workspaceId,
                actorPrincipalId,
                "WorkspaceGroup",
                groupId,
                "group.member_added",
                new { MemberPrincipalId = principalId },
                ct);
        }

        var updated = (await ListAsync(workspaceId, ct)).First(g => g.Id == groupId);
        return RbacOperationResult<WorkspaceGroupResponse>.Ok(updated);
    }

    public async Task<RbacOperationResult<bool>> RemoveMemberAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        Guid groupId,
        Guid principalId,
        CancellationToken ct = default)
    {
        var groupExists = await db.Groups
            .AsNoTracking()
            .AnyAsync(g => g.PrincipalId == groupId && g.WorkspaceId == workspaceId, ct);
        if (!groupExists)
        {
            return RbacOperationResult<bool>.Fail(404, "group_not_found", "未找到指定的用户组。");
        }

        var member = await db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.MemberId == principalId, ct);
        if (member is null)
        {
            return RbacOperationResult<bool>.Fail(404, "group_member_not_found", "该用户不在此用户组中。");
        }

        db.GroupMembers.Remove(member);
        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            workspaceId,
            actorPrincipalId,
            "WorkspaceGroup",
            groupId,
            "group.member_removed",
            new { MemberPrincipalId = principalId },
            ct);

        return RbacOperationResult<bool>.Ok(true);
    }

    private async Task<RbacOperationResult<bool>> ValidateGroupMembersAsync(
        Guid workspaceId,
        IReadOnlyCollection<Guid> memberIds,
        CancellationToken ct)
    {
        var users = await db.Principals
            .AsNoTracking()
            .Where(p => memberIds.Contains(p.Id) && p.Type == PrincipalType.User)
            .Select(p => p.Id)
            .ToHashSetAsync(ct);

        if (users.Count != memberIds.Count)
        {
            return RbacOperationResult<bool>.Fail(400, "invalid_group_member", "用户组成员必须是有效的用户或 Agent（不支持嵌套用户组）。");
        }

        var wsMemberIds = await db.WorkspaceMembers
            .AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId && memberIds.Contains(m.PrincipalId))
            .Select(m => m.PrincipalId)
            .ToHashSetAsync(ct);

        if (wsMemberIds.Count != memberIds.Count)
        {
            return RbacOperationResult<bool>.Fail(400, "principal_not_in_workspace", "目标用户尚未加入当前工作空间。");
        }

        return RbacOperationResult<bool>.Ok(true);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
