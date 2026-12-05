using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Services;
using MaksIT.PostClient.Shared.Mail;
using MaksIT.Results;


namespace MaksIT.PostClient.Controllers;


[ApiController]
[Route("api/mailboxes")]
public class MailboxesController(IMailboxAppService mailboxes) : ControllerBase {
  [HttpGet]
  [ProducesResponseType(typeof(IReadOnlyList<MailboxAccount>), StatusCodes.Status200OK)]
  public IActionResult List() =>
    mailboxes.List().ToActionResult();

  [HttpPost]
  [ProducesResponseType(typeof(MailboxAccount), StatusCodes.Status200OK)]
  public async Task<IActionResult> Upsert(
    [FromBody] MailboxAccount box,
    CancellationToken cancellationToken) =>
    (await mailboxes.UpsertAsync(box, cancellationToken).ConfigureAwait(false)).ToActionResult();

  [HttpDelete("{id}")]
  [ProducesResponseType(StatusCodes.Status204NoContent)]
  public IActionResult Delete(string id) =>
    mailboxes.Delete(id).ToActionResult();

  [HttpGet("{id}/quota")]
  [ProducesResponseType(typeof(MailboxQuota), StatusCodes.Status200OK)]
  public async Task<IActionResult> Quota(string id, CancellationToken cancellationToken) =>
    (await mailboxes.GetQuotaAsync(id, cancellationToken).ConfigureAwait(false)).ToActionResult();

  [HttpPost("{id}/reauth-clear")]
  [ProducesResponseType(typeof(MailboxAccount), StatusCodes.Status200OK)]
  public IActionResult ClearReauth(string id) =>
    mailboxes.ClearReauth(id).ToActionResult();
}
