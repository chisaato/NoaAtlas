namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class ProjectStar
{
    public Guid PrincipalId { get; set; }
    public Guid ProjectId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Principal? Principal { get; set; }
    public Project? Project { get; set; }
}
