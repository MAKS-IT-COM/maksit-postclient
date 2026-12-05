using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Services;
using MaksIT.PostClient.Shared.Mail;
using MaksIT.Results;


namespace MaksIT.PostClient.Controllers;


[ApiController]
[Route("api/rules")]
public class RulesController(IRulesAppService rules) : ControllerBase {
  [HttpGet]
  [ProducesResponseType(typeof(IReadOnlyList<MailRule>), StatusCodes.Status200OK)]
  public IActionResult List() =>
    rules.List().ToActionResult();

  [HttpPut]
  [ProducesResponseType(typeof(IReadOnlyList<MailRule>), StatusCodes.Status200OK)]
  public async Task<IActionResult> Put(
    [FromBody] List<MailRule>? body,
    CancellationToken cancellationToken) =>
    (await rules.PutAsync(body, cancellationToken).ConfigureAwait(false)).ToActionResult();
}
