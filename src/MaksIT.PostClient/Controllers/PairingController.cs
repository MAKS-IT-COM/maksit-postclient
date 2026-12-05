using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Contracts.Pairing;
using MaksIT.PostClient.Services;
using MaksIT.Results;


namespace MaksIT.PostClient.Controllers;


[ApiController]
[Route("api/pairing")]
public class PairingController(IPairingAppService pairing) : ControllerBase {
  [HttpGet("status")]
  [ProducesResponseType(typeof(PairingStatusResponse), StatusCodes.Status200OK)]
  public IActionResult Status() =>
    pairing.Status().ToActionResult();
}
