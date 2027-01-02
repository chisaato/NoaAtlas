using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Data.Configurations;

public sealed class PrincipalConfiguration : IEntityTypeConfiguration<Principal>
{
    public void Configure(EntityTypeBuilder<Principal> e)
    {
        e.ToTable("principals");
        e.HasKey(x => x.Id);
        e.Property(x => x.Type).HasConversion<string>().HasMaxLength(16).IsRequired();
        e.Property(x => x.DisplayName).HasMaxLength(128).IsRequired();
    }
}

public sealed class UserProfileConfiguration : IEntityTypeConfiguration<UserProfile>
{
    public void Configure(EntityTypeBuilder<UserProfile> e)
    {
        e.ToTable("users");
        e.HasKey(x => x.PrincipalId);
        e.Property(x => x.Username).HasMaxLength(64).IsRequired();
        e.Property(x => x.Email).HasMaxLength(255);
        e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        e.Property(x => x.AvatarUrl).HasMaxLength(512);
        e.Property(x => x.PasswordHash).HasMaxLength(512);
        e.Property(x => x.IsInstanceAdmin).HasDefaultValue(false);
        e.Property(x => x.IsDisabled).HasDefaultValue(false);
        e.HasIndex(x => x.Username).IsUnique();
        e.HasIndex(x => x.Email).IsUnique().HasFilter("email IS NOT NULL");
        e.HasOne(x => x.Principal)
            .WithOne(x => x.UserProfile)
            .HasForeignKey<UserProfile>(x => x.PrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class GroupProfileConfiguration : IEntityTypeConfiguration<GroupProfile>
{
    public void Configure(EntityTypeBuilder<GroupProfile> e)
    {
        e.ToTable("groups");
        e.HasKey(x => x.PrincipalId);
        e.Property(x => x.Name).HasMaxLength(128).IsRequired();
        e.Property(x => x.Description).HasMaxLength(512);
        e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        e.HasIndex(x => new { x.WorkspaceId, x.Name })
            .IsUnique()
            .HasFilter("workspace_id IS NOT NULL")
            .HasDatabaseName("ix_groups_workspace_id_name");
        e.HasOne(x => x.Principal)
            .WithOne(x => x.GroupProfile)
            .HasForeignKey<GroupProfile>(x => x.PrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.Workspace)
            .WithMany(x => x.Groups)
            .HasForeignKey(x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class GroupMemberConfiguration : IEntityTypeConfiguration<GroupMember>
{
    public void Configure(EntityTypeBuilder<GroupMember> e)
    {
        e.ToTable("group_members", t =>
            t.HasCheckConstraint("ck_group_members_not_self", "group_id <> member_id"));
        e.HasKey(x => new { x.GroupId, x.MemberId });
        e.Property(x => x.Role).HasMaxLength(32).IsRequired();
        e.HasOne(x => x.Group)
            .WithMany(x => x.Members)
            .HasForeignKey(x => x.GroupId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.Member)
            .WithMany()
            .HasForeignKey(x => x.MemberId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ApiTokenConfiguration : IEntityTypeConfiguration<ApiToken>
{
    public void Configure(EntityTypeBuilder<ApiToken> e)
    {
        e.ToTable("api_tokens");
        e.HasKey(x => x.Id);
        e.Property(x => x.Name).HasMaxLength(128).IsRequired();
        e.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
        e.Property(x => x.TokenPrefix).HasMaxLength(24).IsRequired();
        e.HasIndex(x => x.TokenHash).IsUnique();
        e.HasOne(x => x.Principal)
            .WithMany()
            .HasForeignKey(x => x.PrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class AclEntryConfiguration : IEntityTypeConfiguration<AclEntry>
{
    public void Configure(EntityTypeBuilder<AclEntry> e)
    {
        e.ToTable("acl_entries");
        e.HasKey(x => x.Id);
        e.Property(x => x.ResourceType).HasMaxLength(32).IsRequired();
        e.Property(x => x.Role).HasConversion<string>().HasMaxLength(16).IsRequired();
        e.HasIndex(x => new { x.PrincipalId, x.ResourceType, x.ResourceId }).IsUnique();
        e.HasIndex(x => new { x.ResourceType, x.ResourceId });
        e.HasOne(x => x.Principal)
            .WithMany()
            .HasForeignKey(x => x.PrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> e)
    {
        e.ToTable("refresh_tokens");
        e.HasKey(x => x.Id);
        e.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
        e.Property(x => x.RevokeReason).HasMaxLength(64);
        e.Property(x => x.UserAgent).HasMaxLength(512);
        e.Property(x => x.IpAddress).HasMaxLength(64);
        e.HasIndex(x => x.TokenHash).IsUnique();
        e.HasIndex(x => x.FamilyId);
        e.HasIndex(x => new { x.PrincipalId, x.RevokedAt });
        e.HasOne(x => x.Principal)
            .WithMany()
            .HasForeignKey(x => x.PrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class InstanceSettingsConfiguration : IEntityTypeConfiguration<InstanceSettings>
{
    public void Configure(EntityTypeBuilder<InstanceSettings> e)
    {
        e.ToTable("instance_settings", t =>
            t.HasCheckConstraint("ck_instance_settings_singleton", "id = 1"));
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.LocalRegistrationPolicy)
            .HasConversion<string>()
            .HasMaxLength(24)
            .HasDefaultValue(SignupPolicy.Disabled)
            .IsRequired();
        e.Property(x => x.OidcSignupPolicy)
            .HasConversion<string>()
            .HasMaxLength(24)
            .HasDefaultValue(SignupPolicy.Disabled)
            .IsRequired();
        e.Property(x => x.ProviderPoliciesJson).HasColumnType("jsonb").HasDefaultValue("{}").IsRequired();
        e.HasOne(x => x.UpdatedByPrincipal)
            .WithMany()
            .HasForeignKey(x => x.UpdatedByPrincipalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class InviteCodeConfiguration : IEntityTypeConfiguration<InviteCode>
{
    public void Configure(EntityTypeBuilder<InviteCode> e)
    {
        e.ToTable("invite_codes", t =>
            t.HasCheckConstraint("ck_invite_codes_max_uses", "max_uses >= 1"));
        e.HasKey(x => x.Id);
        e.Property(x => x.CodeHash).HasMaxLength(128).IsRequired();
        e.Property(x => x.CodePrefix).HasMaxLength(24).IsRequired();
        e.Property(x => x.Note).HasMaxLength(256);
        e.HasIndex(x => x.CodeHash).IsUnique();
        e.HasOne(x => x.CreatedByPrincipal)
            .WithMany()
            .HasForeignKey(x => x.CreatedByPrincipalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class ExternalIdentityConfiguration : IEntityTypeConfiguration<ExternalIdentity>
{
    public void Configure(EntityTypeBuilder<ExternalIdentity> e)
    {
        e.ToTable("external_identities");
        e.HasKey(x => x.Id);
        e.Property(x => x.ProviderKey).HasMaxLength(64).IsRequired();
        e.Property(x => x.Issuer).HasMaxLength(512).IsRequired();
        e.Property(x => x.Subject).HasMaxLength(256).IsRequired();
        e.Property(x => x.Email).HasMaxLength(255);
        e.Property(x => x.DisplayName).HasMaxLength(256);
        e.Property(x => x.AvatarUrl).HasMaxLength(512);
        // 全局唯一键严格限定为 (issuer, subject)；email 不建唯一或查找索引
        e.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique();
        e.HasIndex(x => x.PrincipalId);
        e.HasOne(x => x.Principal)
            .WithMany()
            .HasForeignKey(x => x.PrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class OidcAuthStateConfiguration : IEntityTypeConfiguration<OidcAuthState>
{
    public void Configure(EntityTypeBuilder<OidcAuthState> e)
    {
        e.ToTable("oidc_auth_states");
        e.HasKey(x => x.Id);
        e.Property(x => x.StateHash).HasMaxLength(128).IsRequired();
        e.Property(x => x.ProviderKey).HasMaxLength(64).IsRequired();
        e.Property(x => x.Flow).HasMaxLength(16).IsRequired();
        e.Property(x => x.CodeVerifier).HasMaxLength(256).IsRequired();
        e.Property(x => x.Nonce).HasMaxLength(128).IsRequired();
        e.Property(x => x.ReturnUrl).HasMaxLength(1024).IsRequired();
        e.HasIndex(x => x.StateHash).IsUnique();
        e.HasIndex(x => x.ExpiresAt);
        e.HasOne(x => x.ExpectedPrincipal)
            .WithMany()
            .HasForeignKey(x => x.ExpectedPrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PendingLinkTicketConfiguration : IEntityTypeConfiguration<PendingLinkTicket>
{
    public void Configure(EntityTypeBuilder<PendingLinkTicket> e)
    {
        e.ToTable("pending_link_tickets");
        e.HasKey(x => x.Id);
        e.Property(x => x.TicketHash).HasMaxLength(128);
        e.Property(x => x.ProviderKey).HasMaxLength(64).IsRequired();
        e.Property(x => x.Issuer).HasMaxLength(512).IsRequired();
        e.Property(x => x.Subject).HasMaxLength(256).IsRequired();
        e.Property(x => x.Email).HasMaxLength(255);
        e.Property(x => x.DisplayName).HasMaxLength(256);
        e.Property(x => x.AvatarUrl).HasMaxLength(512);
        e.Property(x => x.GroupsJson).HasColumnType("jsonb").HasDefaultValue("[]").IsRequired();
        e.HasIndex(x => x.TicketHash).IsUnique().HasFilter("ticket_hash IS NOT NULL");
        e.HasIndex(x => x.ExpiresAt);
    }
}

public sealed class OidcExchangeCodeConfiguration : IEntityTypeConfiguration<OidcExchangeCode>
{
    public void Configure(EntityTypeBuilder<OidcExchangeCode> e)
    {
        e.ToTable("oidc_exchange_codes");
        e.HasKey(x => x.Id);
        e.Property(x => x.CodeHash).HasMaxLength(128).IsRequired();
        e.Property(x => x.OutcomeType).HasMaxLength(24).IsRequired();
        e.Property(x => x.ProviderKey).HasMaxLength(64).IsRequired();
        e.Property(x => x.ReturnUrl).HasMaxLength(1024).IsRequired();
        e.HasIndex(x => x.CodeHash).IsUnique();
        e.HasIndex(x => x.ExpiresAt);
        e.HasOne(x => x.Principal)
            .WithMany()
            .HasForeignKey(x => x.PrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.PendingLinkTicket)
            .WithMany()
            .HasForeignKey(x => x.PendingLinkTicketId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class CliAuthRequestConfiguration : IEntityTypeConfiguration<CliAuthRequest>
{
    public void Configure(EntityTypeBuilder<CliAuthRequest> e)
    {
        e.ToTable("cli_auth_requests");
        e.HasKey(x => x.Id);
        e.Property(x => x.CodeChallenge).HasMaxLength(128).IsRequired();
        e.Property(x => x.CodeChallengeMethod).HasMaxLength(16).IsRequired();
        e.Property(x => x.State).HasMaxLength(256).IsRequired();
        e.Property(x => x.RedirectUri).HasMaxLength(512);
        e.Property(x => x.Mode).HasMaxLength(16).IsRequired();
        e.Property(x => x.ClientName).HasMaxLength(128).IsRequired();
        e.Property(x => x.CoAuthorName).HasMaxLength(CoAuthorContextAccessor.MaxNameLength);
        e.Property(x => x.ExchangeCodeHash).HasMaxLength(128);
        e.HasIndex(x => x.ExchangeCodeHash).IsUnique().HasFilter("exchange_code_hash IS NOT NULL");
        e.HasIndex(x => x.ExpiresAt);
        e.HasOne(x => x.ApprovedByPrincipal)
            .WithMany()
            .HasForeignKey(x => x.ApprovedByPrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
