using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Services;
using MaksIT.Results;


namespace MaksIT.PostClient.Controllers;


[ApiController]
[Route("api/mailboxes/{id}")]
public class MailboxSendController(IMailMessageAppService messages) : ControllerBase {
  [HttpPost("send")]
  [ProducesResponseType(typeof(SendMailResponse), StatusCodes.Status200OK)]
  public async Task<IActionResult> Send(
    string id,
    [FromBody] MailSendRequest body,
    CancellationToken cancellationToken) =>
    (await messages.SendAsync(id, body, cancellationToken).ConfigureAwait(false)).ToActionResult();
}
