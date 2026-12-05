using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using MaksIT.IdentityHub.Client;
using MaksIT.IdentityHub.Contracts.IdP.Login.Responses;
using MaksIT.Results;


namespace MaksIT.PostClient.Engine.Auth;


public sealed class MailAuthService : IMailAuthService {
  private static readonly JsonSerializerOptions Json = new() {
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true
  };
  private static readonly ConcurrentDictionary<string, SemaphoreSlim> HubRefreshGates =
    new(StringComparer.OrdinalIgnoreCase);
  private readonly ISecretStore _secrets;
  private readonly IIdentityHubIdpClient _hub;
  private readonly bool _renewHubSessions;

  /// <param name="renewHubSessions">
  /// True on the Api host (owns Hub refresh). False on the desktop client (login/enrolment only).
  /// </param>
  public MailAuthService(
    ISecretStore secrets,
    IIdentityHubIdpClient hub,
    bool renewHubSessions = true) {
    _secrets = secrets;
    _hub = hub;
    _renewHubSessions = renewHubSessions;
  }

  public string DesktopLoginUrl(string authKind) =>
    IdentityHubAddress.DesktopLoginUrl(authKind);

  public async Task<Result<MailAuthMaterial>> ResolveAsync(
    MailboxAccount account,
    string? password,
    CancellationToken cancellationToken = default) {
    ArgumentNullException.ThrowIfNull(account);
    var loaded = LoadTokens(account.Id);
    if (!loaded.IsSuccess)
      return FailMaterial(loaded);
    var useOauth = MailAuthKind.IsOAuth(account.AuthKind) || HasMailTokens(loaded.Value);
    if (!useOauth) {
      if (string.IsNullOrWhiteSpace(password))
        return Result<MailAuthMaterial>.BadRequest(null, "Password is required.");
      return Result<MailAuthMaterial>.Ok(new MailAuthMaterial { Password = password });
    }

    if (!_renewHubSessions)
      return Result<MailAuthMaterial>.UnprocessableEntity(
        null,
        "OAuth mailboxes renew on the Postclient Api host. Keep the Api running.");

    if (loaded.Value is null)
      return Result<MailAuthMaterial>.UnprocessableEntity(
        null,
        "Sign in with Google or Microsoft in Account Settings (Identity Hub).");

    var tokens = loaded.Value;
    if (HasHubSession(tokens)) {
      var cached = CachedMailbox(tokens);
      if (cached is not null)
        return cached;
      var refreshed = await RefreshHubMailboxAsync(account.Id, tokens, cancellationToken).ConfigureAwait(false);
      if (refreshed.IsSuccess)
        return refreshed;
      cached = CachedMailbox(tokens);
      if (cached is not null)
        return cached;
      return Result<MailAuthMaterial>.UnprocessableEntity(null, string.Join("; ", refreshed.Messages));
    }

    var leftover = CachedMailbox(tokens);
    if (leftover is not null)
      return leftover;
    return Result<MailAuthMaterial>.UnprocessableEntity(
      null,
      "Sign in again through Identity Hub.");
  }

  /// <summary>
  /// Renews the IdP mailbox token via Hub. Hub vaults IdP refresh; PostClient only keeps Hub session material
  /// so it can call mailbox-token - not for talking to Google/Microsoft directly.
  /// Hub refresh tokens rotate; serialize per mailbox and reload after a lost race.
  /// </summary>
  private async Task<Result<MailAuthMaterial>> RefreshHubMailboxAsync(
    string mailboxId,
    OAuthTokenSet tokens,
    CancellationToken cancellationToken) {
    var gate = HubRefreshGates.GetOrAdd(mailboxId, _ => new SemaphoreSlim(1, 1));
    await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
    try {
      return await RefreshHubMailboxCoreAsync(mailboxId, tokens, cancellationToken).ConfigureAwait(false);
    }
    finally {
      gate.Release();
    }
  }

  private async Task<Result<MailAuthMaterial>> RefreshHubMailboxCoreAsync(
    string mailboxId,
    OAuthTokenSet tokens,
    CancellationToken cancellationToken) {
    // Another waiter may have rotated Hub refresh while we queued - reload before deciding.
    var loaded = LoadTokens(mailboxId);
    if (loaded.IsSuccess && loaded.Value is { } fresh)
      tokens = fresh;

    if (!HubAccessLive(tokens)) {
      var ensured = await EnsureHubAccessAsync(mailboxId, tokens, cancellationToken).ConfigureAwait(false);
      if (!ensured.IsSuccess || ensured.Value is null) {
        var cached = CachedMailbox(LoadTokens(mailboxId).Value ?? tokens);
        if (cached is not null)
          return cached;
        return FailMaterial(ensured);
      }

      tokens = ensured.Value;
    }

    var mailbox = await _hub.GetMailboxAccessTokenAsync(tokens.HubToken, cancellationToken).ConfigureAwait(false);
    if (!mailbox.IsSuccess || mailbox.Value is null || string.IsNullOrWhiteSpace(mailbox.Value.IdpAccessToken))
      return Result<MailAuthMaterial>.UnprocessableEntity(
        null,
        mailbox.IsSuccess ? "Identity Hub did not return a mailbox token." : string.Join("; ", mailbox.Messages));
    tokens.AccessToken = mailbox.Value.IdpAccessToken;
    tokens.AccessExpires = DateTimeOffset.UtcNow.AddMinutes(50);
    var mailboxSaved = SaveTokens(mailboxId, tokens);
    if (!mailboxSaved.IsSuccess)
      return Result<MailAuthMaterial>.UnprocessableEntity(null, string.Join("; ", mailboxSaved.Messages));
    return Result<MailAuthMaterial>.Ok(new MailAuthMaterial {
      UseOAuth = true,
      AccessToken = mailbox.Value.IdpAccessToken
    });
  }

  private async Task<Result<OAuthTokenSet>> EnsureHubAccessAsync(
    string mailboxId,
    OAuthTokenSet tokens,
    CancellationToken cancellationToken) {
    if (string.IsNullOrWhiteSpace(tokens.HubRefreshToken))
      return Result<OAuthTokenSet>.UnprocessableEntity(null, "Sign in again. The Hub session expired.");

    var presented = tokens.HubRefreshToken;
    var session = await _hub.RefreshLoginExternalAsync(
      presented,
      cancellationToken: cancellationToken).ConfigureAwait(false);
    if (session.IsSuccess && session.Value is not null)
      return ApplyHubSession(mailboxId, tokens, session.Value);

    // Lost rotation race: another refresh already replaced Hub refresh on disk.
    var again = LoadTokens(mailboxId);
    if (again.IsSuccess
        && again.Value is { } latest
        && !string.IsNullOrWhiteSpace(latest.HubRefreshToken)
        && !latest.HubRefreshToken.Equals(presented, StringComparison.Ordinal)) {
      if (HubAccessLive(latest))
        return Result<OAuthTokenSet>.Ok(latest);
      session = await _hub.RefreshLoginExternalAsync(
        latest.HubRefreshToken,
        cancellationToken: cancellationToken).ConfigureAwait(false);
      if (session.IsSuccess && session.Value is not null)
        return ApplyHubSession(mailboxId, latest, session.Value);
    }

    return Result<OAuthTokenSet>.UnprocessableEntity(
      null,
      session.IsSuccess
        ? "Sign in again. The Hub session expired."
        : string.Join("; ", session.Messages));
  }

  private Result<OAuthTokenSet> ApplyHubSession(
    string mailboxId,
    OAuthTokenSet tokens,
    RedeemLoginExternalResponse session) {
    tokens.HubToken = session.ExternalLoginAccessToken;
    if (!string.IsNullOrWhiteSpace(session.RefreshToken))
      tokens.HubRefreshToken = session.RefreshToken;
    tokens.HubExpires = AsUtc(session.ExpiresAt);
    if (!string.IsNullOrWhiteSpace(session.Username))
      tokens.Email = session.Username;
    var hubSaved = SaveTokens(mailboxId, tokens);
    if (!hubSaved.IsSuccess)
      return Result<OAuthTokenSet>.UnprocessableEntity(null, string.Join("; ", hubSaved.Messages));
    return Result<OAuthTokenSet>.Ok(tokens);
  }

  private static bool HubAccessLive(OAuthTokenSet tokens) =>
    !string.IsNullOrWhiteSpace(tokens.HubToken)
    && tokens.HubExpires > DateTimeOffset.UtcNow.AddMinutes(2);

  private static Result<MailAuthMaterial>? CachedMailbox(OAuthTokenSet tokens) {
    if (string.IsNullOrWhiteSpace(tokens.AccessToken))
      return null;
    if (tokens.AccessExpires <= DateTimeOffset.UtcNow.AddMinutes(2))
      return null;
    return Result<MailAuthMaterial>.Ok(new MailAuthMaterial {
      UseOAuth = true,
      AccessToken = tokens.AccessToken
    });
  }

  public Task<Result<OAuthTokenSet>> SignInAsync(
    string authKind,
    string? loginHint = null,
    CancellationToken cancellationToken = default) {
    _ = loginHint;
    _ = cancellationToken;
    var kind = MailAuthKind.Normalize(authKind);
    if (!MailAuthKind.IsOAuth(kind))
      return Task.FromResult(Result<OAuthTokenSet>.BadRequest(null, "Choose Gmail or Outlook."));
    return Task.FromResult(Result<OAuthTokenSet>.UnprocessableEntity(
      null,
      "Open Identity Hub: " + DesktopLoginUrl(kind)));
  }

  public Result<OAuthTokenSet> CompleteHubSignIn(string json, string authKind) {
    var payloadJson = HubDesktopSession.Normalize(json);
    if (payloadJson is null)
      return Result<OAuthTokenSet>.BadRequest(null, "Identity Hub session is empty.");
    try {
      var payload = JsonSerializer.Deserialize<HubSession>(payloadJson, Json);
      if (payload is null || string.IsNullOrWhiteSpace(payload.Token))
        return Result<OAuthTokenSet>.UnprocessableEntity(null, "Identity Hub did not return a token.");
      if (string.IsNullOrWhiteSpace(payload.RefreshToken))
        return Result<OAuthTokenSet>.UnprocessableEntity(
          null,
          "Identity Hub did not return a refresh token. Sign in again.");
      return Result<OAuthTokenSet>.Ok(new OAuthTokenSet {
        Provider = MailAuthKind.Normalize(authKind),
        Email = payload.Username ?? "",
        HubToken = payload.Token,
        HubRefreshToken = payload.RefreshToken,
        HubExpires = ParseHubExpires(payload.ExpiresAt)
      });
    }
    catch (Exception ex) {
      return Result<OAuthTokenSet>.UnprocessableEntity(null, ex.Message);
    }
  }

  public async Task<Result<OAuthTokenSet>> CompleteHubSignInAsync(
    string json,
    string authKind,
    CancellationToken cancellationToken = default) {
    var parsed = CompleteHubSignIn(json, authKind);
    if (!parsed.IsSuccess || parsed.Value is null)
      return parsed;
    // Desktop client: parse Hub session only. Api host fetches the first IdP mailbox token
    // and persists Hub refresh for renewals.
    if (!_renewHubSessions)
      return parsed;

    var tokens = parsed.Value;
    var mailbox = await _hub.GetMailboxAccessTokenAsync(tokens.HubToken, cancellationToken).ConfigureAwait(false);
    if (!mailbox.IsSuccess || mailbox.Value is null || string.IsNullOrWhiteSpace(mailbox.Value.IdpAccessToken))
      return Result<OAuthTokenSet>.UnprocessableEntity(
        null,
        mailbox.IsSuccess ? "Identity Hub did not return a mailbox token." : string.Join("; ", mailbox.Messages));
    tokens.AccessToken = mailbox.Value.IdpAccessToken;
    tokens.AccessExpires = DateTimeOffset.UtcNow.AddMinutes(50);
    return Result<OAuthTokenSet>.Ok(tokens);
  }

  public Result SaveTokens(string mailboxId, OAuthTokenSet tokens) {
    ArgumentNullException.ThrowIfNull(tokens);
    if (string.IsNullOrWhiteSpace(mailboxId))
      return Result.BadRequest("Mailbox is required.");
    return _secrets.Put(FileSecretStore.OAuthKey(mailboxId), JsonSerializer.Serialize(tokens, Json));
  }

  public Result DeleteTokens(string mailboxId) =>
    _secrets.Delete(FileSecretStore.OAuthKey(mailboxId));

  public bool HasTokens(string mailboxId) {
    var loaded = LoadTokens(mailboxId);
    return loaded.IsSuccess && HasMailTokens(loaded.Value);
  }

  private static bool HasMailTokens(OAuthTokenSet? tokens) =>
    tokens is not null && (HasHubSession(tokens) || !string.IsNullOrWhiteSpace(tokens.AccessToken));

  private static bool HasHubSession(OAuthTokenSet tokens) =>
    !string.IsNullOrWhiteSpace(tokens.HubToken) || !string.IsNullOrWhiteSpace(tokens.HubRefreshToken);

  private static DateTimeOffset ParseHubExpires(string? value) {
    if (string.IsNullOrWhiteSpace(value))
      return DateTimeOffset.UtcNow.AddHours(1);
    if (DateTimeOffset.TryParse(
          value,
          CultureInfo.InvariantCulture,
          DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
          out var parsed))
      return parsed;
    return DateTimeOffset.UtcNow.AddHours(1);
  }

  private static DateTimeOffset AsUtc(DateTime value) {
    if (value.Kind == DateTimeKind.Utc)
      return new DateTimeOffset(value);
    if (value.Kind == DateTimeKind.Local)
      return new DateTimeOffset(value).ToUniversalTime();
    return new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
  }

  private Result<OAuthTokenSet?> LoadTokens(string mailboxId) {
    var stored = _secrets.Get(FileSecretStore.OAuthKey(mailboxId));
    if (!stored.IsSuccess)
      return Result<OAuthTokenSet?>.UnprocessableEntity(null, string.Join(" ", stored.Messages));
    if (string.IsNullOrWhiteSpace(stored.Value))
      return Result<OAuthTokenSet?>.Ok(null);
    try {
      return Result<OAuthTokenSet?>.Ok(JsonSerializer.Deserialize<OAuthTokenSet>(stored.Value, Json));
    }
    catch (Exception ex) {
      return Result<OAuthTokenSet?>.UnprocessableEntity(null, ex.Message);
    }
  }

  private static Result<MailAuthMaterial> FailMaterial<T>(Result<T> step) =>
    Result<MailAuthMaterial>.UnprocessableEntity(null, string.Join(" ", step.Messages));

  private sealed class HubSession {
    public string? Token { get; set; }

    public string? RefreshToken { get; set; }

    public string? ExpiresAt { get; set; }

    public string? Username { get; set; }
  }
}
