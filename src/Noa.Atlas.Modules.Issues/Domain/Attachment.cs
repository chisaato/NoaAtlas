namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class Attachment
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid? ProjectId { get; set; }
    public Guid? TaskId { get; set; }

    public required string ObjectKey { get; set; }
    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public required string Sha256 { get; set; }

    public Guid UploadedByPrincipalId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Project? Project { get; set; }
    public TaskItem? Task { get; set; }
    public Principal? UploadedByPrincipal { get; set; }
}
