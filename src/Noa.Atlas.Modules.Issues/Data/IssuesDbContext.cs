using System.Text;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Data;

public sealed class IssuesDbContext(DbContextOptions<IssuesDbContext> options) : DbContext(options)
{
    public DbSet<Principal> Principals => Set<Principal>();
    public DbSet<UserProfile> Users => Set<UserProfile>();
    public DbSet<GroupProfile> Groups => Set<GroupProfile>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<AclEntry> AclEntries => Set<AclEntry>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<InstanceSettings> InstanceSettings => Set<InstanceSettings>();
    public DbSet<InviteCode> InviteCodes => Set<InviteCode>();
    public DbSet<ExternalIdentity> ExternalIdentities => Set<ExternalIdentity>();
    public DbSet<OidcAuthState> OidcAuthStates => Set<OidcAuthState>();
    public DbSet<OidcExchangeCode> OidcExchangeCodes => Set<OidcExchangeCode>();
    public DbSet<PendingLinkTicket> PendingLinkTickets => Set<PendingLinkTicket>();
    public DbSet<CliAuthRequest> CliAuthRequests => Set<CliAuthRequest>();

    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<WorkspaceMember> WorkspaceMembers => Set<WorkspaceMember>();

    public DbSet<Workflow> Workflows => Set<Workflow>();
    public DbSet<WorkflowState> WorkflowStates => Set<WorkflowState>();
    public DbSet<Project> Projects => Set<Project>();

    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<ProjectTask> ProjectTasks => Set<ProjectTask>();
    public DbSet<TaskKeyAlias> TaskKeyAliases => Set<TaskKeyAlias>();
    public DbSet<TaskLinkTypeDefinition> TaskLinkTypes => Set<TaskLinkTypeDefinition>();
    public DbSet<TaskLink> TaskLinks => Set<TaskLink>();
    public DbSet<TaskActivity> TaskActivities => Set<TaskActivity>();
    public DbSet<TaskLabel> TaskLabels => Set<TaskLabel>();
    public DbSet<TaskItemLabel> TaskItemLabels => Set<TaskItemLabel>();

    public DbSet<Cycle> Cycles => Set<Cycle>();
    public DbSet<CycleTask> CycleTasks => Set<CycleTask>();
    public DbSet<SavedView> SavedViews => Set<SavedView>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("issues");
        modelBuilder.HasPostgresExtension("ltree");

        modelBuilder.Entity<Principal>(e =>
        {
            e.ToTable("principals");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.DisplayName).HasMaxLength(128).IsRequired();
        });

        modelBuilder.Entity<UserProfile>(e =>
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
        });

        modelBuilder.Entity<GroupProfile>(e =>
        {
            e.ToTable("groups");
            e.HasKey(x => x.PrincipalId);
            e.Property(x => x.Name).HasMaxLength(128).IsRequired();
            e.HasOne(x => x.Principal)
                .WithOne(x => x.GroupProfile)
                .HasForeignKey<GroupProfile>(x => x.PrincipalId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GroupMember>(e =>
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
        });

        modelBuilder.Entity<ApiToken>(e =>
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
        });

        modelBuilder.Entity<AclEntry>(e =>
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
        });

        modelBuilder.Entity<RefreshToken>(e =>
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
        });

        modelBuilder.Entity<InstanceSettings>(e =>
        {
            e.ToTable("instance_settings", t =>
                t.HasCheckConstraint("ck_instance_settings_singleton", "id = 1"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.DefaultRole).HasMaxLength(32).IsRequired();
            e.Property(x => x.WorkspaceOnboardingMode)
                .HasConversion<string>()
                .HasMaxLength(32)
                .HasDefaultValue(WorkspaceOnboardingMode.SharedDefaultWorkspace)
                .IsRequired();
            e.Property(x => x.ProviderPoliciesJson).HasColumnType("jsonb").HasDefaultValue("{}").IsRequired();
            e.HasOne(x => x.DefaultSharedWorkspace)
                .WithMany()
                .HasForeignKey(x => x.DefaultSharedWorkspaceId)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.UpdatedByPrincipal)
                .WithMany()
                .HasForeignKey(x => x.UpdatedByPrincipalId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<InviteCode>(e =>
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
        });

        modelBuilder.Entity<ExternalIdentity>(e =>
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
        });

        modelBuilder.Entity<OidcAuthState>(e =>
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
        });

        modelBuilder.Entity<PendingLinkTicket>(e =>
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
        });

        modelBuilder.Entity<OidcExchangeCode>(e =>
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
        });

        modelBuilder.Entity<CliAuthRequest>(e =>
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
        });

        modelBuilder.Entity<Workspace>(e =>
        {
            e.ToTable("workspaces");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(128).IsRequired();
            e.Property(x => x.Description).HasMaxLength(512);
            e.HasIndex(x => x.OwnerPrincipalId);
            e.HasOne(x => x.OwnerPrincipal)
                .WithMany()
                .HasForeignKey(x => x.OwnerPrincipalId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WorkspaceMember>(e =>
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
        });

        modelBuilder.Entity<Workflow>(e =>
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
        });

        modelBuilder.Entity<WorkflowState>(e =>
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
        });

        modelBuilder.Entity<Project>(e =>
        {
            e.ToTable("projects");
            e.HasKey(x => x.Id);
            e.Property(x => x.Path).HasColumnType("ltree").IsRequired();
            e.Property(x => x.Name).HasMaxLength(128).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.KeyPrefix).HasMaxLength(16);
            e.Property(x => x.Visibility).HasConversion<string>().HasMaxLength(16).IsRequired();

            e.HasIndex(x => x.Path).HasMethod("gist");
            e.HasIndex(x => x.KeyPrefix).IsUnique().HasFilter("key_prefix IS NOT NULL");
            e.HasIndex(x => x.OwnerPrincipalId);
            e.HasIndex(x => x.WorkspaceId);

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

            e.HasOne(x => x.OwnerPrincipal)
                .WithMany()
                .HasForeignKey(x => x.OwnerPrincipalId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TaskItem>(e =>
        {
            e.ToTable("tasks");
            e.HasKey(x => x.Id);
            e.Property(x => x.Number).ValueGeneratedOnAdd().UseIdentityAlwaysColumn();
            e.Property(x => x.ShortKey).HasMaxLength(32);
            e.Property(x => x.Title).HasMaxLength(256).IsRequired();
            e.Property(x => x.Emoji).HasMaxLength(16);
            e.Property(x => x.Resolution).HasConversion<string>().HasMaxLength(24).IsRequired();
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16).IsRequired();

            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => new { x.NamespaceProjectId, x.SeqNum }).IsUnique();
            e.HasIndex(x => x.ShortKey).IsUnique().HasFilter("short_key IS NOT NULL");
            e.HasIndex(x => new { x.ProjectId, x.StateId, x.SortOrder });
            e.HasIndex(x => new { x.ProjectId, x.UpdatedAt, x.Id });
            e.HasIndex(x => new { x.UpdatedAt, x.Id });
            e.HasIndex(x => x.ParentTaskId);
            e.HasIndex(x => x.AssigneePrincipalId);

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
        });

        modelBuilder.Entity<ProjectTask>(e =>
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
        });

        modelBuilder.Entity<TaskKeyAlias>(e =>
        {
            e.ToTable("task_key_aliases");
            e.HasKey(x => x.OldKey);
            e.Property(x => x.OldKey).HasMaxLength(32);
            e.HasIndex(x => x.TaskId);
            e.HasOne(x => x.Task)
                .WithMany(x => x.KeyAliases)
                .HasForeignKey(x => x.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TaskLinkTypeDefinition>(e =>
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
        });

        modelBuilder.Entity<TaskLink>(e =>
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
        });

        modelBuilder.Entity<TaskActivity>(e =>
        {
            e.ToTable("task_activities");
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).HasMaxLength(64).IsRequired();
            e.Property(x => x.Field).HasMaxLength(64);
            e.Property(x => x.OldValue).HasMaxLength(512);
            e.Property(x => x.NewValue).HasMaxLength(512);
            e.Property(x => x.CoAuthorType).HasMaxLength(CoAuthorContextAccessor.MaxTypeLength);
            e.Property(x => x.CoAuthorName).HasMaxLength(CoAuthorContextAccessor.MaxNameLength);
            e.HasIndex(x => new { x.TaskId, x.CreatedAt, x.Id });
            e.HasOne(x => x.Task)
                .WithMany()
                .HasForeignKey(x => x.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ActorPrincipal)
                .WithMany()
                .HasForeignKey(x => x.ActorPrincipalId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TaskLabel>(e =>
        {
            e.ToTable("task_labels");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(64).IsRequired();
            e.Property(x => x.Color).HasMaxLength(24).IsRequired();
            e.Property(x => x.Description).HasMaxLength(256);
            e.Property(x => x.GroupKey).HasMaxLength(48);
            e.Property(x => x.GroupName).HasMaxLength(64);
            e.HasIndex(x => x.WorkspaceId);
            e.HasIndex(x => x.ProjectId);
            e.HasOne(x => x.Workspace)
                .WithMany()
                .HasForeignKey(x => x.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Project)
                .WithMany()
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TaskItemLabel>(e =>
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
        });

        modelBuilder.Entity<Cycle>(e =>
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
        });

        modelBuilder.Entity<CycleTask>(e =>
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
        });

        modelBuilder.Entity<SavedView>(e =>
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
        });

        modelBuilder.Entity<IdempotencyRecord>(e =>
        {
            e.ToTable("idempotency_records");
            e.HasKey(x => x.Id);
            e.Property(x => x.RouteKey).HasMaxLength(128).IsRequired();
            e.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            e.Property(x => x.RequestHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.ResponseBodyJson).IsRequired();
            e.HasIndex(x => new { x.WorkspaceId, x.PrincipalId, x.RouteKey, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => x.ExpiresAt);
        });

        modelBuilder.Entity<Attachment>(e =>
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
        });

        ApplySnakeCaseColumns(modelBuilder);
    }

    private static void ApplySnakeCaseColumns(ModelBuilder modelBuilder)
    {
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                var name = property.GetColumnName();
                if (!string.IsNullOrEmpty(name))
                {
                    property.SetColumnName(ToSnakeCase(name));
                }
            }

            foreach (var key in entity.GetKeys())
            {
                var name = key.GetName();
                if (!string.IsNullOrEmpty(name))
                {
                    key.SetName(ToSnakeCase(name));
                }
            }

            foreach (var fk in entity.GetForeignKeys())
            {
                var name = fk.GetConstraintName();
                if (!string.IsNullOrEmpty(name))
                {
                    fk.SetConstraintName(ToSnakeCase(name));
                }
            }

            foreach (var index in entity.GetIndexes())
            {
                var name = index.GetDatabaseName();
                if (!string.IsNullOrEmpty(name))
                {
                    index.SetDatabaseName(ToSnakeCase(name));
                }
            }
        }
    }

    private static string ToSnakeCase(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        var sb = new StringBuilder(input.Length + 8);
        for (var i = 0; i < input.Length; i++)
        {
            var c = input[i];
            if (char.IsUpper(c))
            {
                if (i > 0 && input[i - 1] != '_' && !char.IsUpper(input[i - 1]))
                {
                    sb.Append('_');
                }
                else if (i > 0 && i + 1 < input.Length && char.IsUpper(input[i - 1]) && char.IsLower(input[i + 1]))
                {
                    sb.Append('_');
                }

                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
