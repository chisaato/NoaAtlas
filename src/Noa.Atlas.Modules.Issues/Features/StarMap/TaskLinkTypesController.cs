using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.StarMap;

[ApiController]
[Route("api")]
public sealed class TaskLinkTypesController(
    TaskLinkTypesService linkTypesService,
    ICurrentPrincipalAccessor principalAccessor) : ControllerBase
{
    public sealed record ApplyLinkTypeTemplateRequest(string TemplateKey, bool DisableOthers = false);

    public sealed record CreateLinkTypeRequest(
        string Key,
        string Name,
        string OutwardLabel,
        string InwardLabel,
        TaskLinkSemantics? Semantics = null,
        bool EnforceAcyclic = true,
        string? Color = "#64748b",
        int SortOrder = 50,
        bool IsEnabled = true);

    public sealed record UpdateLinkTypeRequest(
        string? Name = null,
        string? OutwardLabel = null,
        string? InwardLabel = null,
        TaskLinkSemantics? Semantics = null,
        bool? EnforceAcyclic = null,
        string? Color = null,
        int? SortOrder = null,
        bool? IsEnabled = null);

    [HttpGet("link-types")]
    [EndpointName("listLinkTypes")]
    [ProducesResponseType<IReadOnlyList<TaskLinkTypeResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<TaskLinkTypeResponse>>> List(
        [FromQuery] bool includeDisabled = false,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var items = await linkTypesService.ListAsync(
            includeDisabled,
            includeUsageCount: current.IsInstanceAdmin,
            ct);
        return Ok(items);
    }

    [HttpGet("admin/link-types/templates")]
    [Authorize(Policy = AuthPolicies.InstanceAdmin)]
    [EndpointName("listAdminLinkTypeTemplates")]
    [ProducesResponseType<IReadOnlyList<TaskLinkTypeTemplateResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public ActionResult<IReadOnlyList<TaskLinkTypeTemplateResponse>> ListTemplates()
    {
        return Ok(linkTypesService.GetTemplates());
    }

    [HttpPost("admin/link-types/apply-template")]
    [Authorize(Policy = AuthPolicies.InstanceAdmin)]
    [EndpointName("applyAdminLinkTypeTemplate")]
    [ProducesResponseType<IReadOnlyList<TaskLinkTypeResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<TaskLinkTypeResponse>>> ApplyTemplate(
        [FromBody] ApplyLinkTypeTemplateRequest req,
        CancellationToken ct)
    {
        var (ok, code, error, items) = await linkTypesService.ApplyTemplateAsync(
            req.TemplateKey,
            req.DisableOthers,
            ct);

        if (!ok)
        {
            if (code == "template_not_found")
            {
                return NotFound(new ApiErrorResponse(code, error ?? "未找到指定模板。"));
            }
            return BadRequest(new ApiErrorResponse(code ?? "invalid_template", error ?? "套用模板失败。"));
        }

        return Ok(items!);
    }

    [HttpPost("admin/link-types")]
    [Authorize(Policy = AuthPolicies.InstanceAdmin)]
    [EndpointName("createAdminLinkType")]
    [ProducesResponseType<TaskLinkTypeResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskLinkTypeResponse>> Create(
        [FromBody] CreateLinkTypeRequest req,
        CancellationToken ct)
    {
        var (ok, code, error, item) = await linkTypesService.CreateAsync(
            new CreateTaskLinkTypeInput(
                req.Key,
                req.Name,
                req.OutwardLabel,
                req.InwardLabel,
                req.Semantics ?? TaskLinkSemantics.Directed,
                req.EnforceAcyclic,
                req.Color,
                req.SortOrder,
                req.IsEnabled),
            ct);

        if (!ok)
        {
            if (code == "link_type_key_taken")
            {
                return Conflict(new ApiErrorResponse(code, error ?? "关联类型 Key 已存在。"));
            }
            return BadRequest(new ApiErrorResponse(code ?? "invalid_link_type", error ?? "创建关联类型失败。"));
        }

        return StatusCode(StatusCodes.Status201Created, item);
    }

    [HttpPatch("admin/link-types/{id:guid}")]
    [Authorize(Policy = AuthPolicies.InstanceAdmin)]
    [EndpointName("updateAdminLinkType")]
    [ProducesResponseType<TaskLinkTypeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskLinkTypeResponse>> Update(
        Guid id,
        [FromBody] UpdateLinkTypeRequest req,
        CancellationToken ct)
    {
        var (ok, code, error, item) = await linkTypesService.UpdateAsync(
            id,
            new UpdateTaskLinkTypeInput(
                req.Name,
                req.OutwardLabel,
                req.InwardLabel,
                req.Semantics,
                req.EnforceAcyclic,
                req.Color,
                req.SortOrder,
                req.IsEnabled),
            ct);

        if (!ok)
        {
            return code switch
            {
                "link_type_not_found" => NotFound(new ApiErrorResponse(code, error ?? "未找到指定关联类型。")),
                "link_type_in_use" or "system_link_type_semantics_locked" or "existing_cycle_detected" =>
                    Conflict(new ApiErrorResponse(code, error ?? "无法修改该关联类型。")),
                _ => BadRequest(new ApiErrorResponse(code ?? "invalid_link_type", error ?? "更新关联类型失败。"))
            };
        }

        return Ok(item!);
    }

    [HttpDelete("admin/link-types/{id:guid}")]
    [Authorize(Policy = AuthPolicies.InstanceAdmin)]
    [EndpointName("deleteAdminLinkType")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var (ok, code, error) = await linkTypesService.DeleteAsync(id, ct);
        if (!ok)
        {
            return code switch
            {
                "link_type_not_found" => NotFound(new ApiErrorResponse(code, error ?? "未找到指定关联类型。")),
                _ => Conflict(new ApiErrorResponse(code ?? "link_type_delete_rejected", error ?? "无法删除该关联类型。"))
            };
        }

        return NoContent();
    }
}
