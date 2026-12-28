using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Npgsql;

namespace Noa.Atlas.Modules.Issues.Features.StarMap;

public sealed record StarMapOverviewRefreshRequest(
    Guid? ProjectId = null,
    Guid? CycleId = null,
    int? WindowDays = null,
    bool IncludeClosed = false,
    int? MaxNodes = null);

public sealed record StarMapSnapshotStatusResponse(
    Guid SnapshotId,
    string ScopeKey,
    StarMapSnapshotStatus Status,
    DateTimeOffset RequestedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? Error,
    bool HasPayload);

public sealed class StarMapSnapshotService(
    IssuesDbContext db,
    ProjectAccessService accessService,
    StarMapConstellationService constellationService,
    StarMapSnapshotQueue queue,
    TimeProvider timeProvider,
    ILogger<StarMapSnapshotService> logger)
{
    public const int SyncComputeTaskThreshold = 100;
    public const int MaxErrorLength = 500;
    public static readonly TimeSpan StaleRefreshAge = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ActiveAccessWindow = TimeSpan.FromHours(24);
    public static readonly TimeSpan RetentionWindow = TimeSpan.FromDays(7);

    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static string BuildScopeKey(
        Guid workspaceId,
        Guid principalId,
        HashSet<Guid> accessibleProjectIds,
        Guid? projectId,
        Guid? cycleId,
        int appliedWindowDays,
        bool includeClosed,
        int appliedMaxNodes)
    {
        var accessHash = StarMapConstellationService.ComputeAccessScopeHash(accessibleProjectIds);
        var projectPart = projectId.HasValue ? projectId.Value.ToString("N") : "_";
        var cyclePart = cycleId.HasValue ? cycleId.Value.ToString("N") : "_";
        return $"{workspaceId:N}:{principalId:N}:{accessHash}:{projectPart}:{cyclePart}:{appliedWindowDays}:{(includeClosed ? 1 : 0)}:{appliedMaxNodes}";
    }

    public async Task<StarMapConstellationResponse> GetOrRequestOverviewAsync(
        HashSet<Guid> accessibleProjectIds,
        Guid workspaceId,
        Guid principalId,
        bool isInstanceAdmin,
        Guid? projectId,
        Guid? cycleId,
        bool includeClosed,
        int maxNodes,
        int windowDays,
        bool forceRefresh,
        CancellationToken ct)
    {
        var appliedMaxNodes = Math.Clamp(maxNodes, 1, StarMapConstellationService.HardMaxNodes);
        var appliedWindowDays = Math.Clamp(windowDays, 0, StarMapConstellationService.HardWindowDays);
        var scopeKey = BuildScopeKey(
            workspaceId,
            principalId,
            accessibleProjectIds,
            projectId,
            cycleId,
            appliedWindowDays,
            includeClosed,
            appliedMaxNodes);

        if (forceRefresh)
        {
            await EnqueueRefreshAsync(
                accessibleProjectIds,
                workspaceId,
                principalId,
                isInstanceAdmin,
                projectId,
                cycleId,
                includeClosed,
                appliedMaxNodes,
                appliedWindowDays,
                ct);

            var refreshedSnapshot = await db.StarMapSnapshots
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.ScopeKey == scopeKey, ct);

            return refreshedSnapshot is not null
                ? ToConstellationResponse(refreshedSnapshot, isCached: refreshedSnapshot.PayloadJson is not null)
                : BuildPendingEmptyResponse(appliedMaxNodes, appliedWindowDays, StarMapSnapshotStatus.Queued, timeProvider.GetUtcNow());
        }

        var existing = await db.StarMapSnapshots.FirstOrDefaultAsync(s => s.ScopeKey == scopeKey, ct);
        if (existing is not null)
        {
            var now = timeProvider.GetUtcNow();
            existing.LastAccessedAt = now;
            await db.SaveChangesAsync(ct);

            return ToConstellationResponse(existing, isCached: existing.PayloadJson is not null);
        }

        // 首次冷启动：小规模范围同步计算并落库为 Ready，大规模范围转后台异步计算
        var estimatedCount = await CountCandidateTasksAsync(accessibleProjectIds, projectId, cycleId, ct);
        if (estimatedCount <= SyncComputeTaskThreshold)
        {
            return await ComputeAndPersistInitialSnapshotAsync(
                scopeKey,
                accessibleProjectIds,
                workspaceId,
                principalId,
                isInstanceAdmin,
                projectId,
                cycleId,
                includeClosed,
                appliedMaxNodes,
                appliedWindowDays,
                ct);
        }

        var status = await EnqueueRefreshAsync(
            accessibleProjectIds,
            workspaceId,
            principalId,
            isInstanceAdmin,
            projectId,
            cycleId,
            includeClosed,
            appliedMaxNodes,
            appliedWindowDays,
            ct);

        return BuildPendingEmptyResponse(
            appliedMaxNodes,
            appliedWindowDays,
            status.Status,
            status.RequestedAt,
            status.StartedAt,
            status.CompletedAt,
            status.Error);
    }

    public async Task<StarMapSnapshotStatusResponse> EnqueueRefreshAsync(
        HashSet<Guid> accessibleProjectIds,
        Guid workspaceId,
        Guid principalId,
        bool isInstanceAdmin,
        Guid? projectId,
        Guid? cycleId,
        bool includeClosed,
        int maxNodes,
        int windowDays,
        CancellationToken ct)
    {
        var appliedMaxNodes = Math.Clamp(maxNodes, 1, StarMapConstellationService.HardMaxNodes);
        var appliedWindowDays = Math.Clamp(windowDays, 0, StarMapConstellationService.HardWindowDays);
        var scopeKey = BuildScopeKey(
            workspaceId,
            principalId,
            accessibleProjectIds,
            projectId,
            cycleId,
            appliedWindowDays,
            includeClosed,
            appliedMaxNodes);

        var now = timeProvider.GetUtcNow();
        var existing = await db.StarMapSnapshots.FirstOrDefaultAsync(s => s.ScopeKey == scopeKey, ct);
        if (existing is not null)
        {
            existing.LastAccessedAt = now;
            existing.IsInstanceAdmin = isInstanceAdmin;

            if (existing.Status is StarMapSnapshotStatus.Queued or StarMapSnapshotStatus.Running)
            {
                await db.SaveChangesAsync(ct);
                if (existing.Status == StarMapSnapshotStatus.Queued)
                {
                    queue.Enqueue(existing.Id);
                }
                return ToStatusResponse(existing);
            }

            existing.Status = StarMapSnapshotStatus.Queued;
            existing.RequestedAt = now;
            existing.UpdatedAt = now;
            existing.LastError = null;
            await db.SaveChangesAsync(ct);
            queue.Enqueue(existing.Id);
            return ToStatusResponse(existing);
        }

        var created = new StarMapSnapshot
        {
            ScopeKey = scopeKey,
            WorkspaceId = workspaceId,
            ProjectId = projectId,
            CycleId = cycleId,
            PrincipalId = principalId,
            IsInstanceAdmin = isInstanceAdmin,
            WindowDays = appliedWindowDays,
            IncludeClosed = includeClosed,
            MaxNodes = appliedMaxNodes,
            Status = StarMapSnapshotStatus.Queued,
            RequestedAt = now,
            LastAccessedAt = now,
            UpdatedAt = now
        };

        db.StarMapSnapshots.Add(created);
        try
        {
            await db.SaveChangesAsync(ct);
            queue.Enqueue(created.Id);
            return ToStatusResponse(created);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var concurrent = await db.StarMapSnapshots.FirstAsync(s => s.ScopeKey == scopeKey, ct);
            if (concurrent.Status == StarMapSnapshotStatus.Queued)
            {
                queue.Enqueue(concurrent.Id);
            }
            return ToStatusResponse(concurrent);
        }
    }

    public async Task ProcessSnapshotAsync(Guid snapshotId, CancellationToken ct)
    {
        var snapshot = await db.StarMapSnapshots.FirstOrDefaultAsync(s => s.Id == snapshotId, ct);
        if (snapshot is null)
        {
            return;
        }

        var startedAt = timeProvider.GetUtcNow();
        snapshot.Status = StarMapSnapshotStatus.Running;
        snapshot.StartedAt = startedAt;
        snapshot.UpdatedAt = startedAt;
        snapshot.LastError = null;
        await db.SaveChangesAsync(ct);

        try
        {
            var accessible = await accessService.GetAccessibleProjectIdsAsync(
                snapshot.PrincipalId,
                AclRole.Viewer,
                snapshot.WorkspaceId,
                ct);

            if (snapshot.ProjectId.HasValue && !accessible.Contains(snapshot.ProjectId.Value))
            {
                accessible = [];
            }

            var computed = await constellationService.ComputeOverviewAsync(
                accessible,
                snapshot.ProjectId,
                snapshot.CycleId,
                snapshot.IncludeClosed,
                snapshot.MaxNodes,
                snapshot.WindowDays,
                ct);

            var completedAt = timeProvider.GetUtcNow();
            snapshot.PayloadJson = JsonSerializer.Serialize(computed, SnapshotJsonOptions);
            snapshot.Status = StarMapSnapshotStatus.Ready;
            snapshot.CompletedAt = completedAt;
            snapshot.UpdatedAt = completedAt;
            snapshot.LastError = null;
            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "星图后台快照计算失败: SnapshotId={SnapshotId}, ScopeKey={ScopeKey}", snapshotId, snapshot.ScopeKey);
            db.ChangeTracker.Clear();
            var failed = await db.StarMapSnapshots.FirstOrDefaultAsync(s => s.Id == snapshotId, ct);
            if (failed is not null)
            {
                var failedAt = timeProvider.GetUtcNow();
                failed.Status = StarMapSnapshotStatus.Failed;
                failed.UpdatedAt = failedAt;
                failed.LastError = TruncateError(ex.Message);
                await db.SaveChangesAsync(ct);
            }
        }
    }

    public async Task<IReadOnlyList<Guid>> RecoverPendingSnapshotsAsync(CancellationToken ct)
    {
        var pendingIds = await db.StarMapSnapshots
            .AsNoTracking()
            .Where(s => s.Status == StarMapSnapshotStatus.Queued || s.Status == StarMapSnapshotStatus.Running)
            .OrderBy(s => s.RequestedAt)
            .Select(s => s.Id)
            .ToListAsync(ct);

        foreach (var id in pendingIds)
        {
            queue.Enqueue(id);
        }

        return pendingIds;
    }

    public async Task RunMaintenanceCycleAsync(CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var activeCutoff = now - ActiveAccessWindow;
        var staleCutoff = now - StaleRefreshAge;
        var retentionCutoff = now - RetentionWindow;

        // 1. 清理 7 天未访问的非运行中快照
        await db.StarMapSnapshots
            .Where(s => s.LastAccessedAt < retentionCutoff && s.Status != StarMapSnapshotStatus.Running)
            .ExecuteDeleteAsync(ct);

        // 2. 自动刷新 24 小时内访问过且快照已超过 10 分钟未更新的记录
        var staleSnapshots = await db.StarMapSnapshots
            .Where(s => s.LastAccessedAt >= activeCutoff
                        && s.Status != StarMapSnapshotStatus.Queued
                        && s.Status != StarMapSnapshotStatus.Running
                        && ((s.CompletedAt != null && s.CompletedAt < staleCutoff)
                            || (s.CompletedAt == null && s.UpdatedAt < staleCutoff)))
            .ToListAsync(ct);

        if (staleSnapshots.Count == 0)
        {
            return;
        }

        foreach (var snap in staleSnapshots)
        {
            snap.Status = StarMapSnapshotStatus.Queued;
            snap.RequestedAt = now;
            snap.UpdatedAt = now;
            snap.LastError = null;
        }

        await db.SaveChangesAsync(ct);
        foreach (var snap in staleSnapshots)
        {
            queue.Enqueue(snap.Id);
        }
    }

    private async Task<StarMapConstellationResponse> ComputeAndPersistInitialSnapshotAsync(
        string scopeKey,
        HashSet<Guid> accessibleProjectIds,
        Guid workspaceId,
        Guid principalId,
        bool isInstanceAdmin,
        Guid? projectId,
        Guid? cycleId,
        bool includeClosed,
        int appliedMaxNodes,
        int appliedWindowDays,
        CancellationToken ct)
    {
        var startedAt = timeProvider.GetUtcNow();
        var computed = await constellationService.ComputeOverviewAsync(
            accessibleProjectIds,
            projectId,
            cycleId,
            includeClosed,
            appliedMaxNodes,
            appliedWindowDays,
            ct);

        var completedAt = timeProvider.GetUtcNow();
        var payloadJson = JsonSerializer.Serialize(computed, SnapshotJsonOptions);

        var snapshot = new StarMapSnapshot
        {
            ScopeKey = scopeKey,
            WorkspaceId = workspaceId,
            ProjectId = projectId,
            CycleId = cycleId,
            PrincipalId = principalId,
            IsInstanceAdmin = isInstanceAdmin,
            WindowDays = appliedWindowDays,
            IncludeClosed = includeClosed,
            MaxNodes = appliedMaxNodes,
            Status = StarMapSnapshotStatus.Ready,
            PayloadJson = payloadJson,
            RequestedAt = startedAt,
            StartedAt = startedAt,
            CompletedAt = completedAt,
            LastAccessedAt = completedAt,
            UpdatedAt = completedAt
        };

        db.StarMapSnapshots.Add(snapshot);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var existing = await db.StarMapSnapshots.FirstOrDefaultAsync(s => s.ScopeKey == scopeKey, ct);
            if (existing is not null)
            {
                return ToConstellationResponse(existing, isCached: existing.PayloadJson is not null);
            }
        }

        return computed with
        {
            IsCached = false,
            CachedAt = completedAt,
            SnapshotStatus = StarMapSnapshotStatus.Ready.ToString(),
            SnapshotRequestedAt = startedAt,
            SnapshotStartedAt = startedAt,
            SnapshotCompletedAt = completedAt,
            SnapshotError = null
        };
    }

    private Task<int> CountCandidateTasksAsync(
        HashSet<Guid> accessibleProjectIds,
        Guid? projectId,
        Guid? cycleId,
        CancellationToken ct)
    {
        var query = db.Tasks
            .AsNoTracking()
            .Where(t => accessibleProjectIds.Contains(t.ProjectId) ||
                        t.ProjectLinks.Any(pl => accessibleProjectIds.Contains(pl.ProjectId)));

        if (projectId.HasValue)
        {
            query = query.Where(t => t.ProjectId == projectId.Value || t.ProjectLinks.Any(pl => pl.ProjectId == projectId.Value));
        }

        if (cycleId.HasValue)
        {
            query = query.Where(t => t.CycleLinks.Any(cl => cl.CycleId == cycleId.Value));
        }

        return query.CountAsync(ct);
    }

    private static StarMapConstellationResponse ToConstellationResponse(StarMapSnapshot snapshot, bool isCached)
    {
        if (!string.IsNullOrWhiteSpace(snapshot.PayloadJson))
        {
            var payload = JsonSerializer.Deserialize<StarMapConstellationResponse>(snapshot.PayloadJson, SnapshotJsonOptions);
            if (payload is not null)
            {
                return payload with
                {
                    IsCached = isCached,
                    CachedAt = snapshot.CompletedAt ?? snapshot.UpdatedAt,
                    SnapshotStatus = snapshot.Status.ToString(),
                    SnapshotRequestedAt = snapshot.RequestedAt,
                    SnapshotStartedAt = snapshot.StartedAt,
                    SnapshotCompletedAt = snapshot.CompletedAt,
                    SnapshotError = snapshot.LastError
                };
            }
        }

        return BuildPendingEmptyResponse(
            snapshot.MaxNodes,
            snapshot.WindowDays,
            snapshot.Status,
            snapshot.RequestedAt,
            snapshot.StartedAt,
            snapshot.CompletedAt,
            snapshot.LastError);
    }

    private static StarMapConstellationResponse BuildPendingEmptyResponse(
        int appliedMaxNodes,
        int appliedWindowDays,
        StarMapSnapshotStatus status,
        DateTimeOffset requestedAt,
        DateTimeOffset? startedAt = null,
        DateTimeOffset? completedAt = null,
        string? error = null)
    {
        return new StarMapConstellationResponse(
            [],
            [],
            TotalNodeCount: 0,
            Truncated: false,
            OmittedClosedCount: 0,
            AppliedMaxNodes: appliedMaxNodes,
            Mode: StarMapConstellationService.ModeOverview,
            IsCached: false,
            CachedAt: completedAt,
            WindowDays: appliedWindowDays,
            MaxFanoutPerNode: null,
            OmittedFanoutCount: 0,
            SnapshotStatus: status.ToString(),
            SnapshotRequestedAt: requestedAt,
            SnapshotStartedAt: startedAt,
            SnapshotCompletedAt: completedAt,
            SnapshotError: error);
    }

    private static StarMapSnapshotStatusResponse ToStatusResponse(StarMapSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.ScopeKey,
            snapshot.Status,
            snapshot.RequestedAt,
            snapshot.StartedAt,
            snapshot.CompletedAt,
            snapshot.LastError,
            !string.IsNullOrWhiteSpace(snapshot.PayloadJson));

    private static string TruncateError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "未知快照计算错误。";
        }

        var trimmed = message.Trim();
        return trimmed.Length <= MaxErrorLength ? trimmed : trimmed[..MaxErrorLength];
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation;
}
