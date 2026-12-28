using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Data.Configurations;

public sealed class CycleConfiguration : IEntityTypeConfiguration<Cycle>
{
    public void Configure(EntityTypeBuilder<Cycle> e)
    {
        e.ToTable("cycles");
        e.HasKey(x => x.Id);
        e.Property(x => x.Name).HasMaxLength(128).IsRequired();
        e.Property(x => x.Goal).HasMaxLength(512);
        e.HasIndex(x => x.OwnerPrincipalId);
        e.HasIndex(x => x.WorkspaceId);
        e.HasOne(x => x.Workspace)
            .WithMany(x => x.Cycles)
            .HasForeignKey(x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne(x => x.OwnerPrincipal)
            .WithMany()
            .HasForeignKey(x => x.OwnerPrincipalId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CycleTaskConfiguration : IEntityTypeConfiguration<CycleTask>
{
    public void Configure(EntityTypeBuilder<CycleTask> e)
    {
        e.ToTable("cycle_tasks");
        e.HasKey(x => new { x.CycleId, x.TaskId });
        e.HasOne(x => x.Cycle)
            .WithMany(x => x.Tasks)
            .HasForeignKey(x => x.CycleId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.Task)
            .WithMany(x => x.CycleLinks)
            .HasForeignKey(x => x.TaskId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class SavedViewConfiguration : IEntityTypeConfiguration<SavedView>
{
    public void Configure(EntityTypeBuilder<SavedView> e)
    {
        e.ToTable("saved_views");
        e.HasKey(x => x.Id);
        e.Property(x => x.Name).HasMaxLength(128).IsRequired();
        e.Property(x => x.Jql).HasMaxLength(2000).IsRequired();
        e.Property(x => x.DisplayType).HasConversion<string>().HasMaxLength(24).IsRequired();
        e.Property(x => x.ColumnAxis).HasMaxLength(32).IsRequired();
        e.Property(x => x.SwimlaneAxis).HasMaxLength(32).IsRequired();
        e.Property(x => x.Density).HasMaxLength(24).IsRequired();
        e.HasIndex(x => new { x.OwnerPrincipalId, x.SortOrder });
        e.HasIndex(x => x.WorkspaceId);
        e.HasOne(x => x.Workspace)
            .WithMany(x => x.SavedViews)
            .HasForeignKey(x => x.WorkspaceId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne(x => x.OwnerPrincipal)
            .WithMany()
            .HasForeignKey(x => x.OwnerPrincipalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> e)
    {
        e.ToTable("idempotency_records");
        e.HasKey(x => x.Id);
        e.Property(x => x.RouteKey).HasMaxLength(128).IsRequired();
        e.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
        e.Property(x => x.RequestHash).HasMaxLength(64).IsRequired();
        e.Property(x => x.ResponseBodyJson).IsRequired();
        e.HasIndex(x => new { x.WorkspaceId, x.PrincipalId, x.RouteKey, x.IdempotencyKey }).IsUnique();
        e.HasIndex(x => x.ExpiresAt);
    }
}

public sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> e)
    {
        e.ToTable("attachments");
        e.HasKey(x => x.Id);
        e.Property(x => x.ObjectKey).HasMaxLength(512).IsRequired();
        e.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        e.Property(x => x.ContentType).HasMaxLength(128).IsRequired();
        e.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
        e.HasIndex(x => x.ObjectKey).IsUnique();
        e.HasIndex(x => x.ProjectId);
        e.HasIndex(x => x.TaskId);
        e.HasIndex(x => x.UploadedByPrincipalId);
        e.HasOne(x => x.Project)
            .WithMany()
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.SetNull);
        e.HasOne(x => x.Task)
            .WithMany()
            .HasForeignKey(x => x.TaskId)
            .OnDelete(DeleteBehavior.SetNull);
        e.HasOne(x => x.UploadedByPrincipal)
            .WithMany()
            .HasForeignKey(x => x.UploadedByPrincipalId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StarMapSnapshotConfiguration : IEntityTypeConfiguration<StarMapSnapshot>
{
    public void Configure(EntityTypeBuilder<StarMapSnapshot> e)
    {
        e.ToTable("starmap_snapshots");
        e.HasKey(x => x.Id);
        e.Property(x => x.ScopeKey).HasMaxLength(256).IsRequired();
        e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        e.Property(x => x.PayloadJson).HasColumnType("jsonb");
        e.Property(x => x.LastError).HasMaxLength(500);
        e.HasIndex(x => x.ScopeKey).IsUnique();
        e.HasIndex(x => x.Status);
        e.HasIndex(x => x.LastAccessedAt);
        e.HasIndex(x => x.WorkspaceId);
    }
}
