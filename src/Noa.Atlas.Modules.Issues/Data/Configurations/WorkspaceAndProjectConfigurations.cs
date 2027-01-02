using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Projects;

namespace Noa.Atlas.Modules.Issues.Data.Configurations;

public sealed class WorkspaceConfiguration : IEntityTypeConfiguration<Workspace>
{
    public void Configure(EntityTypeBuilder<Workspace> e)
    {
        e.ToTable("workspaces");
        e.HasKey(x => x.Id);
        e.Property(x => x.Name).HasMaxLength(128).IsRequired();
        e.Property(x => x.Description).HasMaxLength(512);
        e.HasIndex(x => x.OwnerPrincipalId);
        e.HasIndex(x => x.DefaultWorkflowId);
        e.HasIndex(x => x.DefaultPermissionSchemeId);
        e.HasOne(x => x.OwnerPrincipal)
            .WithMany()
            .HasForeignKey(x => x.OwnerPrincipalId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne(x => x.DefaultWorkflow)
            .WithMany()
            .HasForeignKey(x => x.DefaultWorkflowId)
            .OnDelete(DeleteBehavior.SetNull);
        e.HasOne(x => x.DefaultPermissionScheme)
            .WithMany()
            .HasForeignKey(x => x.DefaultPermissionSchemeId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class WorkspaceMemberConfiguration : IEntityTypeConfiguration<WorkspaceMember>
{
    public void Configure(EntityTypeBuilder<WorkspaceMember> e)
    {
        e.ToTable("workspace_members");
        e.HasKey(x => new { x.WorkspaceId, x.PrincipalId });
        e.Property(x => x.Role).HasConversion<string>().HasMaxLength(16).IsRequired();
        e.Property(x => x.IsDefault).HasDefaultValue(false);
        e.HasIndex(x => x.PrincipalId, "ix_workspace_members_principal_id");
        e.HasIndex(x => x.PrincipalId, "ix_workspace_members_principal_default")
            .IsUnique()
            .HasFilter("is_default = true");
        e.HasOne(x => x.Workspace)
            .WithMany(x => x.Members)
            .HasForeignKey(x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.Principal)
            .WithMany()
            .HasForeignKey(x => x.PrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.InvitedByPrincipal)
            .WithMany()
            .HasForeignKey(x => x.InvitedByPrincipalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class WorkflowConfiguration : IEntityTypeConfiguration<Workflow>
{
    public void Configure(EntityTypeBuilder<Workflow> e)
    {
        e.ToTable("workflows");
        e.HasKey(x => x.Id);
        e.Property(x => x.Key).HasMaxLength(64).IsRequired();
        e.Property(x => x.Name).HasMaxLength(128).IsRequired();
        e.Property(x => x.Description).HasMaxLength(512);
        e.HasIndex(x => x.Key)
            .IsUnique()
            .HasFilter("workspace_id IS NULL")
            .HasDatabaseName("ix_workflows_key_system");
        e.HasIndex(x => new { x.WorkspaceId, x.Key })
            .IsUnique()
            .HasFilter("workspace_id IS NOT NULL")
            .HasDatabaseName("ix_workflows_workspace_id_key");
        e.HasOne(x => x.Workspace)
            .WithMany(x => x.Workflows)
            .HasForeignKey(x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class WorkflowStateConfiguration : IEntityTypeConfiguration<WorkflowState>
{
    public void Configure(EntityTypeBuilder<WorkflowState> e)
    {
        e.ToTable("workflow_states");
        e.HasKey(x => x.Id);
        e.Property(x => x.Name).HasMaxLength(64).IsRequired();
        e.Property(x => x.Category).HasConversion<string>().HasMaxLength(16).IsRequired();
        e.Property(x => x.Color).HasMaxLength(32).IsRequired();
        e.HasIndex(x => new { x.WorkflowId, x.SortOrder });
        e.HasOne(x => x.Workflow)
            .WithMany(x => x.States)
            .HasForeignKey(x => x.WorkflowId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class WorkflowTransitionConfiguration : IEntityTypeConfiguration<WorkflowTransition>
{
    public void Configure(EntityTypeBuilder<WorkflowTransition> e)
    {
        e.ToTable("workflow_transitions", t =>
            t.HasCheckConstraint("ck_workflow_transitions_not_self", "from_state_id <> to_state_id"));
        e.HasKey(x => x.Id);
        e.Property(x => x.Name).HasMaxLength(64);
        e.HasIndex(x => new { x.WorkflowId, x.FromStateId, x.ToStateId }).IsUnique();
        e.HasOne(x => x.Workflow)
            .WithMany(x => x.Transitions)
            .HasForeignKey(x => x.WorkflowId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.FromState)
            .WithMany()
            .HasForeignKey(x => x.FromStateId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.ToState)
            .WithMany()
            .HasForeignKey(x => x.ToStateId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> e)
    {
        e.ToTable("projects");
        e.HasKey(x => x.Id);
        e.Property(x => x.Path).HasColumnType("ltree").IsRequired();
        e.Property(x => x.Name).HasMaxLength(128).IsRequired();
        e.Property(x => x.Description).HasMaxLength(2000);
        e.Property(x => x.AgentInstructions)
            .HasColumnName("agent_instructions")
            .HasMaxLength(ProjectsService.MaxAgentInstructionsLength);
        e.Property(x => x.KeyPrefix).HasMaxLength(16);
        e.Property(x => x.Visibility).HasConversion<string>().HasMaxLength(16).IsRequired();

        e.HasIndex(x => x.Path).HasMethod("gist");
        e.HasIndex(x => new { x.WorkspaceId, x.KeyPrefix }).IsUnique().HasFilter("key_prefix IS NOT NULL");
        e.HasIndex(x => x.OwnerPrincipalId);
        e.HasIndex(x => x.WorkspaceId);
        e.HasIndex(x => x.LabelSetId);
        e.HasIndex(x => x.PermissionSchemeId);

        e.HasOne(x => x.Workspace)
            .WithMany(x => x.Projects)
            .HasForeignKey(x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.Parent)
            .WithMany(x => x.Children)
            .HasForeignKey(x => x.ParentId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.Workflow)
            .WithMany()
            .HasForeignKey(x => x.WorkflowId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(x => x.LabelSet)
            .WithMany()
            .HasForeignKey(x => x.LabelSetId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(x => x.PermissionScheme)
            .WithMany()
            .HasForeignKey(x => x.PermissionSchemeId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(x => x.OwnerPrincipal)
            .WithMany()
            .HasForeignKey(x => x.OwnerPrincipalId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ProjectStarConfiguration : IEntityTypeConfiguration<ProjectStar>
{
    public void Configure(EntityTypeBuilder<ProjectStar> e)
    {
        e.ToTable("project_stars");
        e.HasKey(x => new { x.PrincipalId, x.ProjectId });
        e.HasIndex(x => new { x.PrincipalId, x.CreatedAt });

        e.HasOne(x => x.Principal)
            .WithMany()
            .HasForeignKey(x => x.PrincipalId)
            .OnDelete(DeleteBehavior.Cascade);

        e.HasOne(x => x.Project)
            .WithMany()
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
