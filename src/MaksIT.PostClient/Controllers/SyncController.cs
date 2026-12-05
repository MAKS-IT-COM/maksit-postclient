using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Contracts.Sync;
using MaksIT.PostClient.Services;
using MaksIT.Results;


namespace MaksIT.PostClient.Controllers;


[ApiController]
[Route("api/sync")]
public class SyncController(ISyncAppService sync) : ControllerBase {
  [HttpGet("status")]
  [ProducesResponseType(typeof(SyncStatusResponse), StatusCodes.Status200OK)]
  public IActionResult Status() =>
    sync.Status().ToActionResult();

  [HttpPost("pass")]
  [ProducesResponseType(typeof(SyncPassResponse), StatusCodes.Status200OK)]
  public async Task<IActionResult> Pass(CancellationToken cancellationToken) =>
    (await sync.RunPassAsync(cancellationToken).ConfigureAwait(false)).ToActionResult();

  [HttpPost("wake")]
  [ProducesResponseType(StatusCodes.Status202Accepted)]
  public IActionResult Wake() =>
    sync.Wake().ToActionResult();
}
