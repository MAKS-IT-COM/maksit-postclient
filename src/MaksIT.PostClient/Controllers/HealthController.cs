using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Contracts.Health;
using MaksIT.PostClient.Services;
using MaksIT.Results;


namespace MaksIT.PostClient.Controllers;


[ApiController]
[Route("health")]
public class HealthController(IHealthAppService health) : ControllerBase {
  [HttpGet("live")]
  [ProducesResponseType(typeof(HealthLiveResponse), StatusCodes.Status200OK)]
  public IActionResult Live() =>
    health.Live().ToActionResult();

  [HttpGet("ready")]
  [ProducesResponseType(typeof(HealthReadyResponse), StatusCodes.Status200OK)]
  public IActionResult Ready() =>
    health.Ready().ToActionResult();
}
