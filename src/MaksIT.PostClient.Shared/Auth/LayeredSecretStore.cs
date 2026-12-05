using MaksIT.Results;


namespace MaksIT.PostClient.Shared.Auth;


/// <summary>
/// User profile secrets with the machine shared store for published mailboxes.
/// Mailbox password and OAuth keys always mirror to shared on write.
/// OAuth reads prefer the machine store - the Api host owns Hub refresh rotation there;
/// a stale user copy must not win after the host rotates the refresh token.
/// </summary>
public sealed class LayeredSecretStore : ISecretStore {
  private readonly ISecretStore _user;
  private readonly ISecretStore _shared;

  public LayeredSecretStore(ISecretStore user, ISecretStore shared) {
    _user = user ?? throw new ArgumentNullException(nameof(user));
    _shared = shared ?? throw new ArgumentNullException(nameof(shared));
  }

  public Result Put(string key, string secret) {
    var saved = _user.Put(key, secret);
    if (!saved.IsSuccess)
      return saved;
    if (IsMailboxScoped(key))
      return _shared.Put(key, secret);
    var published = _shared.Get(key);
    if (published.IsSuccess && !string.IsNullOrWhiteSpace(published.Value))
      return _shared.Put(key, secret);
    return saved;
  }

  private static bool IsMailboxScoped(string key) =>
    key.StartsWith("mailbox:", StringComparison.OrdinalIgnoreCase)
    || key.StartsWith("oauth:", StringComparison.OrdinalIgnoreCase);

  private static bool IsOauthKey(string key) =>
    key.StartsWith("oauth:", StringComparison.OrdinalIgnoreCase);

  public Result<string?> Get(string key) {
    if (IsOauthKey(key)) {
      var shared = _shared.Get(key);
      if (shared.IsSuccess && !string.IsNullOrWhiteSpace(shared.Value))
        return shared;
      return _user.Get(key);
    }

    var user = _user.Get(key);
    if (user.IsSuccess && !string.IsNullOrWhiteSpace(user.Value))
      return user;
    return _shared.Get(key);
  }

  /// <summary>Drops a leftover user-profile oauth copy so migration cannot overwrite the host.</summary>
  public Result DiscardUserOauth(string mailboxId) {
    if (string.IsNullOrWhiteSpace(mailboxId))
      return Result.BadRequest("Mailbox id is required.");
    return _user.Delete(FileSecretStore.OAuthKey(mailboxId));
  }

  public Result Delete(string key) {
    _user.Delete(key);
    _shared.Delete(key);
    return Result.Ok();
  }

  /// <summary>Moves mailbox password and OAuth tokens into the shared store.</summary>
  public Result PublishMailbox(string mailboxId) =>
    SharedSecretStore.PublishMailbox(_user, mailboxId);

  /// <summary>Moves mailbox password and OAuth tokens back into the user store.</summary>
  public Result WithdrawMailbox(string mailboxId) =>
    SharedSecretStore.WithdrawMailbox(_user, mailboxId);
}
