using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public sealed class AuthzTelemetry(ILogger<AuthzTelemetry> logger)
{
    public const string MeterName = "Noa.Atlas.Authz";

    public static readonly Meter Meter = new(MeterName, "1.0.0");
    public static readonly ActivitySource ActivitySource = new(MeterName, "1.0.0");

    private static readonly Counter<long> DecisionsCounter = Meter.CreateCounter<long>(
        "atlas.authz.decisions",
        unit: "{decision}",
        description: "Count of authorization evaluations by permission, decision, source, and scope.");

    private static readonly Histogram<double> EvaluationDurationMs = Meter.CreateHistogram<double>(
        "atlas.authz.evaluation.duration",
        unit: "ms",
        description: "Authorization evaluation latency in milliseconds.");

    public void RecordDecision(
        PermissionScope scope,
        string permissionKey,
        bool allowed,
        PermissionDecisionSource source,
        Guid principalId,
        Guid? workspaceId,
        Guid? projectId,
        double elapsedMs)
    {
        var decisionTag = allowed ? "allow" : "deny";
        var tags = new TagList
        {
            { "permission", permissionKey },
            { "decision", decisionTag },
            { "source", source.ToString() },
            { "scope", scope.ToString() }
        };

        DecisionsCounter.Add(1, tags);
        EvaluationDurationMs.Record(elapsedMs, tags);

        if (!allowed)
        {
            logger.LogWarning(
                "Authz denied: scope={Scope} permission={Permission} source={Source} principalId={PrincipalId} workspaceId={WorkspaceId} projectId={ProjectId} elapsedMs={ElapsedMs:F2}",
                scope,
                permissionKey,
                source,
                principalId,
                workspaceId,
                projectId,
                elapsedMs);
        }
    }
}

public sealed class AuthzAuditWriter(IssuesDbContext db)
{
    public async Task RecordAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        string targetType,
        Guid targetId,
        string action,
        object summary,
        CancellationToken ct = default)
    {
        db.AuthzAuditEvents.Add(new AuthzAuditEvent
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            ActorPrincipalId = actorPrincipalId,
            TargetType = targetType,
            TargetId = targetId,
            Action = action,
            SummaryJson = JsonSerializer.Serialize(summary),
            CreatedAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(ct);
    }
}
