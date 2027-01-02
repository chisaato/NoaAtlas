using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Data.Configurations;

public sealed class PermissionSchemeConfiguration : IEntityTypeConfiguration<PermissionScheme>
{
    public void Configure(EntityTypeBuilder<PermissionScheme> e)
    {
        e.ToTable("permission_schemes");
        e.HasKey(x => x.Id);
        e.Property(x => x.Key).HasMaxLength(64);
        e.Property(x => x.Name).HasMaxLength(128).IsRequired();
        e.Property(x => x.Description).HasMaxLength(512);
        e.Property(x => x.IsSystem).HasDefaultValue(false);
        e.Property(x => x.IsDefault).HasDefaultValue(false);
        e.HasIndex(x => x.Key)
            .IsUnique()
            .HasFilter("workspace_id IS NULL")
            .HasDatabaseName("ix_permission_schemes_key_system");
        e.HasIndex(x => new { x.WorkspaceId, x.Name })
            .IsUnique()
            .HasFilter("workspace_id IS NOT NULL")
            .HasDatabaseName("ix_permission_schemes_workspace_id_name");
        e.HasOne(x => x.Workspace)
            .WithMany(x => x.PermissionSchemes)
            .HasForeignKey(x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PermissionSchemeRuleConfiguration : IEntityTypeConfiguration<PermissionSchemeRule>
{
    public void Configure(EntityTypeBuilder<PermissionSchemeRule> e)
    {
        e.ToTable("permission_scheme_rules");
        e.HasKey(x => x.Id);
        e.Property(x => x.PermissionKey).HasMaxLength(64).IsRequired();
        e.Property(x => x.SubjectType).HasConversion<string>().HasMaxLength(24).IsRequired();
        e.Property(x => x.SubjectKey).HasMaxLength(64);
        e.Property(x => x.Effect).HasConversion<string>().HasMaxLength(16).IsRequired();
        e.HasIndex(x => new { x.PermissionSchemeId, x.PermissionKey });
        e.HasIndex(x => x.SubjectPrincipalId);
        e.HasOne(x => x.PermissionScheme)
            .WithMany(x => x.Rules)
            .HasForeignKey(x => x.PermissionSchemeId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.SubjectPrincipal)
            .WithMany()
            .HasForeignKey(x => x.SubjectPrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProjectPermissionOverrideConfiguration : IEntityTypeConfiguration<ProjectPermissionOverride>
{
    public void Configure(EntityTypeBuilder<ProjectPermissionOverride> e)
    {
        e.ToTable("project_permission_overrides");
        e.HasKey(x => x.Id);
        e.Property(x => x.PermissionKey).HasMaxLength(64).IsRequired();
        e.Property(x => x.Effect).HasConversion<string>().HasMaxLength(16).IsRequired();
        e.Property(x => x.Reason).HasMaxLength(512);
        e.HasIndex(x => new { x.ProjectId, x.PrincipalId, x.PermissionKey }).IsUnique();
        e.HasIndex(x => x.PrincipalId);
        e.HasOne(x => x.Project)
            .WithMany(x => x.PermissionOverrides)
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.Principal)
            .WithMany()
            .HasForeignKey(x => x.PrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.UpdatedByPrincipal)
            .WithMany()
            .HasForeignKey(x => x.UpdatedByPrincipalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class AuthzAuditEventConfiguration : IEntityTypeConfiguration<AuthzAuditEvent>
{
    public void Configure(EntityTypeBuilder<AuthzAuditEvent> e)
    {
        e.ToTable("authz_audit_events");
        e.HasKey(x => x.Id);
        e.Property(x => x.TargetType).HasMaxLength(48).IsRequired();
        e.Property(x => x.Action).HasMaxLength(64).IsRequired();
        e.Property(x => x.SummaryJson).HasColumnType("jsonb").HasDefaultValue("{}").IsRequired();
        e.HasIndex(x => new { x.WorkspaceId, x.CreatedAt });
        e.HasOne(x => x.Workspace)
            .WithMany()
            .HasForeignKey(x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.ActorPrincipal)
            .WithMany()
            .HasForeignKey(x => x.ActorPrincipalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
