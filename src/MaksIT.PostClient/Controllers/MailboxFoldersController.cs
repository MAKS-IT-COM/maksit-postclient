using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Contracts.Common;
using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Services;
using MaksIT.Results;


namespace MaksIT.PostClient.Controllers;


[ApiController]
[Route("api/mailboxes/{id}/folders")]
public class MailboxFoldersController(IMailFolderAppService folders) : ControllerBase {
  [HttpGet]
  [ProducesResponseType(typeof(IReadOnlyList<MailFolderInfo>), StatusCodes.Status200OK)]
  public async Task<IActionResult> List(string id, CancellationToken cancellationToken) =>
    (await folders.ListAsync(id, cancellationToken).ConfigureAwait(false)).ToActionResult();

  [HttpPost]
  [ProducesResponseType(typeof(OkResponse), StatusCodes.Status200OK)]
  public async Task<IActionResult> Create(
    string id,
    [FromBody] FolderCreateRequest body,
    CancellationToken cancellationToken) =>
    (await folders.CreateAsync(id, body, cancellationToken).ConfigureAwait(false)).ToActionResult();

  [HttpPut]
  [ProducesResponseType(typeof(OkResponse), StatusCodes.Status200OK)]
  public async Task<IActionResult> Rename(
    string id,
    [FromBody] FolderRenameRequest body,
    CancellationToken cancellationToken) =>
    (await folders.RenameAsync(id, body, cancellationToken).ConfigureAwait(false)).ToActionResult();

  [HttpDelete]
  [ProducesResponseType(StatusCodes.Status204NoContent)]
  public async Task<IActionResult> Delete(
    string id,
    [FromQuery] string? folder,
    CancellationToken cancellationToken) =>
    (await folders.DeleteAsync(id, folder, cancellationToken).ConfigureAwait(false)).ToActionResult();

  [HttpPost("empty")]
  [ProducesResponseType(typeof(OkResponse), StatusCodes.Status200OK)]
  public async Task<IActionResult> EmptyFolder(
    string id,
    [FromBody] FolderEmptyRequest body,
    CancellationToken cancellationToken) =>
    (await folders.EmptyAsync(id, body, cancellationToken).ConfigureAwait(false)).ToActionResult();
}
