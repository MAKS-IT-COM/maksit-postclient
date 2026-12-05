using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Contracts.Common;
using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Engine.Query;
using MaksIT.PostClient.Services;
using MaksIT.Results;


namespace MaksIT.PostClient.Controllers;


[ApiController]
[Route("api/mailboxes/{id}/messages")]
public class MailboxMessagesController(IMailMessageAppService messages) : ControllerBase {
  [HttpGet]
  [ProducesResponseType(typeof(IReadOnlyList<MailArchiveHeader>), StatusCodes.Status200OK)]
  public IActionResult List(string id, [FromQuery] string? folder) =>
    messages.List(id, folder).ToActionResult();

  [HttpGet("{uid:long}/body")]
  [ProducesResponseType(typeof(MailMessageBody), StatusCodes.Status200OK)]
  public async Task<IActionResult> Body(
    string id,
    long uid,
    [FromQuery] string? folder,
    CancellationToken cancellationToken) =>
    (await messages.GetBodyAsync(id, uid, folder, cancellationToken).ConfigureAwait(false)).ToActionResult();

  [HttpPost("move")]
  [ProducesResponseType(typeof(OkResponse), StatusCodes.Status200OK)]
  public async Task<IActionResult> Move(
    string id,
    [FromBody] MoveMessagesRequest body,
    CancellationToken cancellationToken) =>
    (await messages.MoveAsync(id, body, cancellationToken).ConfigureAwait(false)).ToActionResult();

  [HttpPost("flags")]
  [ProducesResponseType(typeof(OkResponse), StatusCodes.Status200OK)]
  public async Task<IActionResult> Flags(
    string id,
    [FromBody] FlagMessagesRequest body,
    CancellationToken cancellationToken) =>
    (await messages.SetFlagsAsync(id, body, cancellationToken).ConfigureAwait(false)).ToActionResult();
}
