using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace Noa.Atlas.Modules.Issues.Features.Meta;

[ApiController]
[Route("api/meta")]
[AllowAnonymous]
public sealed class MetaController(IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    [EndpointName("getServerMeta")]
    [ProducesResponseType(typeof(ServerMetaResponse), StatusCodes.Status200OK)]
    public ActionResult<ServerMetaResponse> Get()
    {
        return Ok(ServerMeta.Build(configuration));
    }
}
