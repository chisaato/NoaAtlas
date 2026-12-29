using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Data.Configurations;

public sealed class TaskItemConfiguration : IEntityTypeConfiguration<TaskItem>
{
    public void Configure(EntityTypeBuilder<TaskItem> e)
    {
        e.ToTable("tasks");
        e.HasKey(x => x.Id);
        e.Property(x => x.Number).ValueGeneratedOnAdd().UseIdentityAlwaysColumn();
        e.Property(x => x.ShortKey).HasMaxLength(32);
        e.Property(x => x.Title).HasMaxLength(256).IsRequired();
        e.Property(x => x.Emoji).HasMaxLength(16);
        e.Property(x => x.Resolution).HasConversion<string>().HasMaxLength(24).IsRequired();
        e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16).IsRequired();
        e.Property(x => x.MetadataJson)
            .HasColumnName("metadata")
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'{}'::jsonb")
            .IsRequired();

        e.HasIndex(x => x.Number).IsUnique();
        e.HasIndex(x => new { x.NamespaceProjectId, x.SeqNum }).IsUnique();
        e.HasIndex(x => new { x.WorkspaceId, x.ShortKey }).IsUnique().HasFilter("short_key IS NOT NULL");
        e.HasIndex(x => x.WorkspaceId);
        e.HasIndex(x => new { x.ProjectId, x.StateId, x.SortOrder });
        e.HasIndex(x => new { x.ProjectId, x.UpdatedAt, x.Id });
        e.HasIndex(x => new { x.UpdatedAt, x.Id });
        e.HasIndex(x => x.ParentTaskId);
        e.HasIndex(x => x.AssigneePrincipalId);
        e.HasIndex(x => x.MetadataJson).HasMethod("gin").HasDatabaseName("ix_tasks_metadata_gin");

        e.HasOne(x => x.Project)
            .WithMany(x => x.OwnedTasks)
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        e.HasOne(x => x.NamespaceProject)
            .WithMany()
            .HasForeignKey(x => x.NamespaceProjectId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.ParentTask)
            .WithMany(x => x.ChildTasks)
            .HasForeignKey(x => x.ParentTaskId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(x => x.State)
            .WithMany()
            .HasForeignKey(x => x.StateId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.AssigneePrincipal)
            .WithMany()
            .HasForeignKey(x => x.AssigneePrincipalId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(x => x.CreatorPrincipal)
            .WithMany()
            .HasForeignKey(x => x.CreatorPrincipalId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ProjectTaskConfiguration : IEntityTypeConfiguration<ProjectTask>
{
    public void Configure(EntityTypeBuilder<ProjectTask> e)
    {
        e.ToTable("project_tasks");
        e.HasKey(x => new { x.ProjectId, x.TaskId });
        e.HasOne(x => x.Project)
            .WithMany(x => x.MountedTasks)
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.Task)
            .WithMany(x => x.ProjectLinks)
            .HasForeignKey(x => x.TaskId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class TaskKeyAliasConfiguration : IEntityTypeConfiguration<TaskKeyAlias>
{
    public void Configure(EntityTypeBuilder<TaskKeyAlias> e)
    {
        e.ToTable("task_key_aliases");
        e.HasKey(x => new { x.WorkspaceId, x.OldKey });
        e.Property(x => x.OldKey).HasMaxLength(32);
        e.HasIndex(x => x.TaskId);
        e.HasOne(x => x.Task)
            .WithMany(x => x.KeyAliases)
            .HasForeignKey(x => x.TaskId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class TaskLinkTypeDefinitionConfiguration : IEntityTypeConfiguration<TaskLinkTypeDefinition>
{
    public void Configure(EntityTypeBuilder<TaskLinkTypeDefinition> e)
    {
        e.ToTable("task_link_types");
        e.HasKey(x => x.Id);
        e.Property(x => x.Key).HasMaxLength(48).IsRequired();
        e.Property(x => x.Name).HasMaxLength(64).IsRequired();
        e.Property(x => x.OutwardLabel).HasMaxLength(64).IsRequired();
        e.Property(x => x.InwardLabel).HasMaxLength(64).IsRequired();
        e.Property(x => x.Semantics).HasConversion<string>().HasMaxLength(24).IsRequired();
        e.Property(x => x.Color).HasMaxLength(32).IsRequired();
        e.HasIndex(x => x.Key).IsUnique().HasDatabaseName("ux_task_link_types_key");
    }
}

public sealed class TaskLinkConfiguration : IEntityTypeConfiguration<TaskLink>
{
    public void Configure(EntityTypeBuilder<TaskLink> e)
    {
        e.ToTable("task_links", t =>
            t.HasCheckConstraint("ck_task_links_not_self", "source_task_id <> target_task_id"));
        e.HasKey(x => new { x.SourceTaskId, x.TargetTaskId, x.LinkTypeDefinitionId });
        e.Property(x => x.LinkType).HasConversion<string>().HasMaxLength(24);
        e.HasIndex(x => new { x.TargetTaskId, x.LinkTypeDefinitionId });
        e.HasIndex(x => x.LinkTypeDefinitionId);
        e.HasOne(x => x.SourceTask)
            .WithMany()
            .HasForeignKey(x => x.SourceTaskId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.TargetTask)
            .WithMany()
            .HasForeignKey(x => x.TargetTaskId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.LinkTypeDefinition)
            .WithMany()
            .HasForeignKey(x => x.LinkTypeDefinitionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TaskActivityConfiguration : IEntityTypeConfiguration<TaskActivity>
{
    public void Configure(EntityTypeBuilder<TaskActivity> e)
    {
        e.ToTable("task_activities");
        e.HasKey(x => x.Id);
        e.Property(x => x.Action).HasMaxLength(64).IsRequired();
        e.Property(x => x.Field).HasMaxLength(64);
        e.Property(x => x.OldValue).HasMaxLength(512);
        e.Property(x => x.NewValue).HasMaxLength(512);
        e.Property(x => x.MetadataJson)
            .HasColumnName("metadata")
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'{}'::jsonb")
            .IsRequired();
        e.HasIndex(x => new { x.TaskId, x.CreatedAt, x.Id });
        e.HasIndex(x => x.MetadataJson).HasMethod("gin").HasDatabaseName("ix_task_activities_metadata_gin");
        e.HasOne(x => x.Task)
            .WithMany()
            .HasForeignKey(x => x.TaskId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.ActorPrincipal)
            .WithMany()
            .HasForeignKey(x => x.ActorPrincipalId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class LabelSetConfiguration : IEntityTypeConfiguration<LabelSet>
{
    public void Configure(EntityTypeBuilder<LabelSet> e)
    {
        e.ToTable("label_sets");
        e.HasKey(x => x.Id);
        e.Property(x => x.Name).HasMaxLength(64).IsRequired();
        e.Property(x => x.Description).HasMaxLength(256);
        e.Property(x => x.IsDefault).HasDefaultValue(false);
        e.HasIndex(x => x.WorkspaceId);
        e.HasOne(x => x.Workspace)
            .WithMany(x => x.LabelSets)
            .HasForeignKey(x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class TaskLabelConfiguration : IEntityTypeConfiguration<TaskLabel>
{
    public void Configure(EntityTypeBuilder<TaskLabel> e)
    {
        e.ToTable("task_labels");
        e.HasKey(x => x.Id);
        e.Property(x => x.Name).HasMaxLength(64).IsRequired();
        e.Property(x => x.Color).HasMaxLength(24).IsRequired();
        e.Property(x => x.Description).HasMaxLength(256);
        e.Property(x => x.GroupKey).HasMaxLength(48);
        e.Property(x => x.GroupName).HasMaxLength(64);
        e.HasIndex(x => x.WorkspaceId);
        e.HasIndex(x => x.LabelSetId);
        e.HasOne(x => x.Workspace)
            .WithMany()
            .HasForeignKey(x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.LabelSet)
            .WithMany(x => x.Labels)
            .HasForeignKey(x => x.LabelSetId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class TaskItemLabelConfiguration : IEntityTypeConfiguration<TaskItemLabel>
{
    public void Configure(EntityTypeBuilder<TaskItemLabel> e)
    {
        e.ToTable("task_item_labels");
        e.HasKey(x => new { x.TaskItemId, x.LabelId });
        e.HasIndex(x => new { x.LabelId, x.TaskItemId });
        e.HasOne(x => x.TaskItem)
            .WithMany(x => x.LabelLinks)
            .HasForeignKey(x => x.TaskItemId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.Label)
            .WithMany(x => x.TaskLinks)
            .HasForeignKey(x => x.LabelId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
