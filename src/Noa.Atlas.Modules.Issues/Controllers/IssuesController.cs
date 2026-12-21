using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Controllers;

[ApiController]
[Route("api/issues")]
public sealed class IssuesController(IssuesDbContext db) : ControllerBase
{
    public sealed record CreateIssueRequest(
        string ProjectKey,
        string Title,
        string? Description,
        IssueStatus Status = IssueStatus.Todo,
        IssuePriority Priority = IssuePriority.Medium);

    public sealed record UpdateIssueRequest(
        string? Title,
        string? Description,
        IssueStatus? Status,
        IssuePriority? Priority,
        double? SortOrder);

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? projectKey,
        [FromQuery] IssueStatus? status,
        CancellationToken ct)
    {
        var query = db.Issues.AsNoTracking().Include(i => i.Project).AsQueryable();

        if (!string.IsNullOrWhiteSpace(projectKey))
        {
            var key = projectKey.Trim().ToUpperInvariant();
            query = query.Where(i => i.Project != null && i.Project.Key == key);
        }

        if (status.HasValue)
        {
            query = query.Where(i => i.Status == status.Value);
        }

        var items = await query
            .OrderBy(i => i.Status)
            .ThenBy(i => i.SortOrder)
            .ThenBy(i => i.CreatedAt)
            .Select(i => new
            {
                i.Id,
                i.ProjectId,
                ProjectKey = i.Project!.Key,
                i.Identifier,
                i.Title,
                i.Description,
                i.Status,
                i.Priority,
                i.SortOrder,
                i.CreatedAt,
                i.UpdatedAt
            })
            .ToListAsync(ct);

        return Ok(items);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var issue = await db.Issues
            .AsNoTracking()
            .Include(i => i.Project)
            .Where(i => i.Id == id)
            .Select(i => new
            {
                i.Id,
                i.ProjectId,
                ProjectKey = i.Project!.Key,
                i.Identifier,
                i.Title,
                i.Description,
                i.Status,
                i.Priority,
                i.SortOrder,
                i.CreatedAt,
                i.UpdatedAt
            })
            .FirstOrDefaultAsync(ct);

        return issue is null ? NotFound() : Ok(issue);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateIssueRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ProjectKey) || string.IsNullOrWhiteSpace(request.Title))
        {
            return BadRequest(new { error = "ProjectKey 和 Title 不能为空。" });
        }

        var key = request.ProjectKey.Trim().ToUpperInvariant();
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Key == key, ct);
        if (project is null)
        {
            return NotFound(new { error = $"未找到项目 '{key}'。" });
        }

        var number = project.NextIssueNumber++;
        var issue = new Issue
        {
            ProjectId = project.Id,
            Identifier = $"{project.Key}-{number}",
            Title = request.Title.Trim(),
            Description = request.Description?.Trim(),
            Status = request.Status,
            Priority = request.Priority,
            SortOrder = number * 1000d
        };

        db.Issues.Add(issue);
        await db.SaveChangesAsync(ct);

        return Created($"/api/issues/{issue.Id}", new
        {
            issue.Id,
            issue.ProjectId,
            ProjectKey = project.Key,
            issue.Identifier,
            issue.Title,
            issue.Description,
            issue.Status,
            issue.Priority,
            issue.SortOrder,
            issue.CreatedAt,
            issue.UpdatedAt
        });
    }

    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateIssueRequest request, CancellationToken ct)
    {
        var issue = await db.Issues.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (issue is null)
        {
            return NotFound();
        }

        if (!string.IsNullOrWhiteSpace(request.Title))
        {
            issue.Title = request.Title.Trim();
        }

        if (request.Description is not null)
        {
            issue.Description = request.Description.Trim();
        }

        if (request.Status.HasValue)
        {
            issue.Status = request.Status.Value;
        }

        if (request.Priority.HasValue)
        {
            issue.Priority = request.Priority.Value;
        }

        if (request.SortOrder.HasValue)
        {
            issue.SortOrder = request.SortOrder.Value;
        }

        issue.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return Ok(new
        {
            issue.Id,
            issue.Identifier,
            issue.Title,
            issue.Description,
            issue.Status,
            issue.Priority,
            issue.SortOrder,
            issue.UpdatedAt
        });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var issue = await db.Issues.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (issue is null)
        {
            return NotFound();
        }

        db.Issues.Remove(issue);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
