using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Services;
using MaksIT.PostClient.Shared.Tls;
using MaksIT.Results;


namespace MaksIT.PostClient.Controllers;


[ApiController]
[Route("api/connection")]
public class ConnectionController(IPairingAppService pairing) : ControllerBase {
  [HttpGet]
  [ProducesResponseType(typeof(ApiConnectionInfo), StatusCodes.Status200OK)]
  public IActionResult Get() =>
    pairing.Connection().ToActionResult();
}
