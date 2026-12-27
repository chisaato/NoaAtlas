using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class RefreshToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PrincipalId { get; set; }
    public Guid FamilyId { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset IssuedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset FamilyCreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public Guid? ReplacedByTokenId { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokeReason { get; set; }
    public string? UserAgent { get; set; }
    public string? IpAddress { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    public Principal? Principal { get; set; }
}

public sealed class InstanceSettings
{
    public int Id { get; set; } = 1;
    public bool AllowLocalRegistration { get; set; }
    public bool AllowOidcCreateUser { get; set; }
    public string DefaultRole { get; set; } = "Member";
    public WorkspaceOnboardingMode WorkspaceOnboardingMode { get; set; } = WorkspaceOnboardingMode.SharedDefaultWorkspace;
    public Guid? DefaultSharedWorkspaceId { get; set; }
    public string ProviderPoliciesJson { get; set; } = "{}";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByPrincipalId { get; set; }

    public Workspace? DefaultSharedWorkspace { get; set; }
    public Principal? UpdatedByPrincipal { get; set; }
}

public sealed class InviteCode
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string CodeHash { get; set; }
    public required string CodePrefix { get; set; }
    public string? Note { get; set; }
    public int MaxUses { get; set; } = 1;
    public int UsedCount { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? CreatedByPrincipalId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Principal? CreatedByPrincipal { get; set; }
}

public sealed class ExternalIdentity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PrincipalId { get; set; }
    public required string ProviderKey { get; set; }
    public required string Issuer { get; set; }
    public required string Subject { get; set; }
    public string? Email { get; set; }
    public string? DisplayName { get; set; }
    public string? AvatarUrl { get; set; }
    public DateTimeOffset LinkedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLoginAt { get; set; }

    public Principal? Principal { get; set; }
}

public sealed class OidcAuthState
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string StateHash { get; set; }
    public required string ProviderKey { get; set; }
    public required string Flow { get; set; }
    public required string CodeVerifier { get; set; }
    public required string Nonce { get; set; }
    public required string ReturnUrl { get; set; }
    public Guid? ExpectedPrincipalId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }

    public Principal? ExpectedPrincipal { get; set; }
}

public sealed class OidcExchangeCode
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string CodeHash { get; set; }
    public required string OutcomeType { get; set; }
    public Guid? PrincipalId { get; set; }
    public Guid? PendingLinkTicketId { get; set; }
    public required string ProviderKey { get; set; }
    public required string ReturnUrl { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }

    public Principal? Principal { get; set; }
    public PendingLinkTicket? PendingLinkTicket { get; set; }
}

public sealed class CliAuthRequest
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string CodeChallenge { get; set; }
    public required string CodeChallengeMethod { get; set; }
    public required string State { get; set; }
    public string? RedirectUri { get; set; }
    public required string Mode { get; set; }
    public required string ClientName { get; set; }
    public string? CoAuthorName { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public Guid? ApprovedByPrincipalId { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? DeniedAt { get; set; }
    public string? ExchangeCodeHash { get; set; }
    public DateTimeOffset? ExchangeCodeExpiresAt { get; set; }
    public DateTimeOffset? ExchangeCodeConsumedAt { get; set; }

    public Principal? ApprovedByPrincipal { get; set; }
}

public sealed class PendingLinkTicket
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string? TicketHash { get; set; }
    public required string ProviderKey { get; set; }
    public required string Issuer { get; set; }
    public required string Subject { get; set; }
    public string? Email { get; set; }
    public string? DisplayName { get; set; }
    public string? AvatarUrl { get; set; }
    public string GroupsJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
}
