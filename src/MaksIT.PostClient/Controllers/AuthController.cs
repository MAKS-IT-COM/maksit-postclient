using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Contracts.Auth;
using MaksIT.PostClient.Services;
using MaksIT.Results;


namespace MaksIT.PostClient.Controllers;


[ApiController]
[Route("api/auth")]
public class AuthController(IAuthAppService auth) : ControllerBase {
  [HttpGet("login-url")]
  [ProducesResponseType(typeof(LoginUrlResponse), StatusCodes.Status200OK)]
  public IActionResult LoginUrl([FromQuery] string kind) =>
    auth.LoginUrl(kind).ToActionResult();

  [HttpPost("complete")]
  [ProducesResponseType(typeof(AuthCompleteResponse), StatusCodes.Status200OK)]
  public async Task<IActionResult> Complete(
    [FromBody] AuthCompleteRequest request,
    CancellationToken cancellationToken) =>
    (await auth.CompleteAsync(request, cancellationToken).ConfigureAwait(false)).ToActionResult();
}
