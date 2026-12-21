using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Controllers;

[ApiController]
[Route("api/projects")]
public sealed class ProjectsController(IssuesDbContext db) : ControllerBase
{
    public sealed record CreateProjectRequest(string Key, string Name, string? Description);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var projects = await db.Projects
            .AsNoTracking()
            .OrderBy(p => p.CreatedAt)
            .Select(p => new
            {
                p.Id,
                p.Key,
                p.Name,
                p.Description,
                p.NextIssueNumber,
                IssueCount = p.Issues.Count,
                p.CreatedAt
            })
            .ToListAsync(ct);

        return Ok(projects);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateProjectRequest request, CancellationToken ct)
    {
        var normalizedKey = request.Key.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normalizedKey) || string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { error = "Key 和 Name 不能为空。" });
        }

        if (await db.Projects.AnyAsync(p => p.Key == normalizedKey, ct))
        {
            return Conflict(new { error = $"项目 Key '{normalizedKey}' 已存在。" });
        }

        var project = new Project
        {
            Key = normalizedKey,
            Name = request.Name.Trim(),
            Description = request.Description?.Trim()
        };

        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);

        return Created($"/api/projects/{project.Id}", new
        {
            project.Id,
            project.Key,
            project.Name,
            project.Description,
            project.CreatedAt
        });
    }
}
