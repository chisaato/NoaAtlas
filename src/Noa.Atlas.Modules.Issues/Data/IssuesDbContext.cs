using System.Text;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Data;

public sealed class IssuesDbContext(DbContextOptions<IssuesDbContext> options) : DbContext(options)
{
    public DbSet<Principal> Principals => Set<Principal>();
    public DbSet<UserProfile> Users => Set<UserProfile>();
    public DbSet<GroupProfile> Groups => Set<GroupProfile>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<AclEntry> AclEntries => Set<AclEntry>();
    public DbSet<PermissionScheme> PermissionSchemes => Set<PermissionScheme>();
    public DbSet<PermissionSchemeRule> PermissionSchemeRules => Set<PermissionSchemeRule>();
    public DbSet<ProjectPermissionOverride> ProjectPermissionOverrides => Set<ProjectPermissionOverride>();
    public DbSet<AuthzAuditEvent> AuthzAuditEvents => Set<AuthzAuditEvent>();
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
    public DbSet<WorkflowTransition> WorkflowTransitions => Set<WorkflowTransition>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectStar> ProjectStars => Set<ProjectStar>();

    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<ProjectTask> ProjectTasks => Set<ProjectTask>();
    public DbSet<TaskKeyAlias> TaskKeyAliases => Set<TaskKeyAlias>();
    public DbSet<TaskLinkTypeDefinition> TaskLinkTypes => Set<TaskLinkTypeDefinition>();
    public DbSet<TaskLink> TaskLinks => Set<TaskLink>();
    public DbSet<TaskActivity> TaskActivities => Set<TaskActivity>();
    public DbSet<LabelSet> LabelSets => Set<LabelSet>();
    public DbSet<TaskLabel> TaskLabels => Set<TaskLabel>();
    public DbSet<TaskItemLabel> TaskItemLabels => Set<TaskItemLabel>();

    public DbSet<Cycle> Cycles => Set<Cycle>();
    public DbSet<CycleTask> CycleTasks => Set<CycleTask>();
    public DbSet<SavedView> SavedViews => Set<SavedView>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<StarMapSnapshot> StarMapSnapshots => Set<StarMapSnapshot>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("issues");
        modelBuilder.HasPostgresExtension("ltree");

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IssuesDbContext).Assembly);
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
