using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Data;

public sealed class IssuesDbContext(DbContextOptions<IssuesDbContext> options) : DbContext(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Issue> Issues => Set<Issue>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // 每个 Orchard 模块使用独立的 PostgreSQL Schema，便于模块化隔离与演进
        modelBuilder.HasDefaultSchema("issues");

        modelBuilder.Entity<Project>(entity =>
        {
            entity.ToTable("projects");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Key).HasMaxLength(16).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(2000);
            entity.HasIndex(x => x.Key).IsUnique();
        });

        modelBuilder.Entity<Issue>(entity =>
        {
            entity.ToTable("issues");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Identifier).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(256).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.Priority).HasConversion<string>().HasMaxLength(32);

            entity.HasIndex(x => x.Identifier).IsUnique();
            entity.HasIndex(x => new { x.ProjectId, x.Status, x.SortOrder });

            entity.HasOne(x => x.Project)
                .WithMany(x => x.Issues)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
