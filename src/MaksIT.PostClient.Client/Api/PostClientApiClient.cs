using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using MaksIT.PostClient.Contracts.Auth;
using MaksIT.PostClient.Contracts.Mail;
using MaksIT.PostClient.Contracts.Sync;
using MaksIT.PostClient.Shared.Auth;
using MaksIT.PostClient.Shared.Mail;
using MaksIT.PostClient.Shared.Tls;
using MaksIT.Results;


namespace MaksIT.PostClient.Client.Api;


/// <summary>
/// HTTPS client for the local PostClient Api with install-cert pin and Bearer Api key.
/// Remote IMAP/SMTP/POP3 work goes through these calls; the UI never opens those protocols itself.
/// </summary>
public sealed class PostClientApiClient : IDisposable {
  private static readonly JsonSerializerOptions Json = new() {
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true
  };

  private readonly HttpClient _http;
  private readonly ApiConnectionInfo _connection;

  public PostClientApiClient(ApiConnectionInfo connection, string apiKey, HttpClient? http = null) {
    _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    if (string.IsNullOrWhiteSpace(apiKey))
      throw new ArgumentException("Api key is required.", nameof(apiKey));
    if (http is not null) {
      _http = http;
      if (_http.DefaultRequestHeaders.Authorization is null)
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
      return;
    }

    var handler = new HttpClientHandler {
      ServerCertificateCustomValidationCallback = Pin
    };
    _http = new HttpClient(handler) {
      BaseAddress = new Uri(connection.BaseUrl.TrimEnd('/') + "/"),
      Timeout = TimeSpan.FromSeconds(120)
    };
    _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
  }

  public string BaseUrl => _connection.BaseUrl;

  public async Task<Result> PingAsync(CancellationToken cancellationToken = default) {
    try {
      using var response = await _http.GetAsync("health/live", cancellationToken).ConfigureAwait(false);
      return await Result.FromHttpResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result.BadRequest(ex.Message);
    }
  }

  /// <summary>
  /// Live health plus an authenticated Api call so a wrong key is not reported as "connected".
  /// </summary>
  public async Task<Result> VerifyPairingAsync(CancellationToken cancellationToken = default) {
    var live = await PingAsync(cancellationToken).ConfigureAwait(false);
    if (!live.IsSuccess)
      return live;

    try {
      using var response = await _http.GetAsync("api/sync/status", cancellationToken).ConfigureAwait(false);
      return await Result.FromHttpResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result.BadRequest(ex.Message);
    }
  }

  public async Task<Result<SyncStatusResponse>> SyncStatusAsync(CancellationToken cancellationToken = default) {
    try {
      using var response = await _http.GetAsync("api/sync/status", cancellationToken).ConfigureAwait(false);
      return await Result<SyncStatusResponse>.FromHttpResponseAsync(response, cancellationToken)
        .ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result<SyncStatusResponse>.BadRequest(null, ex.Message);
    }
  }

  public async Task<Result> CompleteHubAsync(
    string mailboxId,
    string authKind,
    string json,
    CancellationToken cancellationToken = default) {
    try {
      using var response = await _http.PostAsJsonAsync(
        "api/auth/complete",
        new AuthCompleteRequest {
          MailboxId = mailboxId,
          AuthKind = authKind,
          Json = json
        },
        Json,
        cancellationToken).ConfigureAwait(false);
      return await Result.FromHttpResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result.BadRequest(ex.Message);
    }
  }

  public async Task<Result<IReadOnlyList<MailFolderInfo>>> ListFoldersAsync(
    string mailboxId,
    CancellationToken cancellationToken = default) {
    try {
      using var response = await _http.GetAsync(
        "api/mailboxes/" + Uri.EscapeDataString(mailboxId) + "/folders",
        cancellationToken).ConfigureAwait(false);
      var parsed = await Result<List<MailFolderInfo>>.FromHttpResponseAsync(response, cancellationToken)
        .ConfigureAwait(false);
      return parsed.IsSuccess
        ? Result<IReadOnlyList<MailFolderInfo>>.Ok(parsed.Value ?? [])
        : parsed.ToResultOfType<IReadOnlyList<MailFolderInfo>>(null)!;
    }
    catch (Exception ex) {
      return Result<IReadOnlyList<MailFolderInfo>>.BadRequest(null, ex.Message);
    }
  }

  public async Task<Result<MailMessageBody>> GetMessageAsync(
    string mailboxId,
    string folder,
    uint uid,
    CancellationToken cancellationToken = default) {
    try {
      var url = "api/mailboxes/"
        + Uri.EscapeDataString(mailboxId)
        + "/messages/"
        + uid
        + "/body?folder="
        + Uri.EscapeDataString(folder ?? "Inbox");
      using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
      return await Result<MailMessageBody>.FromHttpResponseAsync(response, cancellationToken)
        .ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result<MailMessageBody>.BadRequest(null, ex.Message);
    }
  }

  public async Task<Result<MailboxQuota?>> GetQuotaAsync(
    string mailboxId,
    CancellationToken cancellationToken = default) {
    try {
      using var response = await _http.GetAsync(
        "api/mailboxes/" + Uri.EscapeDataString(mailboxId) + "/quota",
        cancellationToken).ConfigureAwait(false);
      return await Result<MailboxQuota?>.FromHttpResponseAsync(response, cancellationToken)
        .ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result<MailboxQuota?>.BadRequest(null, ex.Message);
    }
  }

  public Task<Result> MoveMessagesAsync(
    string mailboxId,
    string fromFolder,
    IReadOnlyList<uint> ids,
    string toFolder,
    CancellationToken cancellationToken = default) =>
    PostOkAsync(
      "api/mailboxes/" + Uri.EscapeDataString(mailboxId) + "/messages/move",
      new MoveMessagesRequest {
        FromFolder = fromFolder,
        ToFolder = toFolder,
        Ids = ids.ToList()
      },
      cancellationToken);

  public Task<Result> SetMessageFlagsAsync(
    string mailboxId,
    string folder,
    IReadOnlyList<uint> ids,
    MailFlagUpdate update,
    CancellationToken cancellationToken = default) =>
    PostOkAsync(
      "api/mailboxes/" + Uri.EscapeDataString(mailboxId) + "/messages/flags",
      new FlagMessagesRequest {
        Folder = folder,
        Ids = ids.ToList(),
        Seen = update.Seen,
        Flagged = update.Flagged,
        Deleted = update.Deleted
      },
      cancellationToken);

  public Task<Result> CreateFolderAsync(
    string mailboxId,
    string name,
    string? parentFolder,
    CancellationToken cancellationToken = default) =>
    PostOkAsync(
      "api/mailboxes/" + Uri.EscapeDataString(mailboxId) + "/folders",
      new FolderCreateRequest { Name = name, ParentFolder = parentFolder },
      cancellationToken);

  public Task<Result> RenameFolderAsync(
    string mailboxId,
    string folder,
    string? parentFolder,
    string name,
    CancellationToken cancellationToken = default) =>
    PutOkAsync(
      "api/mailboxes/" + Uri.EscapeDataString(mailboxId) + "/folders",
      new FolderRenameRequest {
        Folder = folder,
        ParentFolder = parentFolder,
        Name = name
      },
      cancellationToken);

  public async Task<Result> DeleteFolderAsync(
    string mailboxId,
    string folder,
    CancellationToken cancellationToken = default) {
    try {
      var url = "api/mailboxes/"
        + Uri.EscapeDataString(mailboxId)
        + "/folders?folder="
        + Uri.EscapeDataString(folder);
      using var response = await _http.DeleteAsync(url, cancellationToken).ConfigureAwait(false);
      return await Result.FromHttpResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result.BadRequest(ex.Message);
    }
  }

  public Task<Result> EmptyFolderAsync(
    string mailboxId,
    string folder,
    string? trashFolder,
    CancellationToken cancellationToken = default) =>
    PostOkAsync(
      "api/mailboxes/" + Uri.EscapeDataString(mailboxId) + "/folders/empty",
      new FolderEmptyRequest { Folder = folder, TrashFolder = trashFolder },
      cancellationToken);

  public async Task<Result<string>> SendAsync(
    string mailboxId,
    MailSendRequest request,
    CancellationToken cancellationToken = default) {
    try {
      using var response = await _http.PostAsJsonAsync(
        "api/mailboxes/" + Uri.EscapeDataString(mailboxId) + "/send",
        request,
        Json,
        cancellationToken).ConfigureAwait(false);
      var parsed = await Result<SendMailResponse>.FromHttpResponseAsync(response, cancellationToken)
        .ConfigureAwait(false);
      return parsed.IsSuccess
        ? Result<string>.Ok(parsed.Value?.MessageId ?? "")
        : parsed.ToResultOfType<string>(null)!;
    }
    catch (Exception ex) {
      return Result<string>.BadRequest(null, ex.Message);
    }
  }

  public async Task<Result<SyncPassResponse>> RunPassAsync(CancellationToken cancellationToken = default) {
    try {
      using var response = await _http.PostAsync("api/sync/pass", null, cancellationToken)
        .ConfigureAwait(false);
      return await Result<SyncPassResponse>.FromHttpResponseAsync(response, cancellationToken)
        .ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result<SyncPassResponse>.BadRequest(null, ex.Message);
    }
  }

  public async Task<Result> WakeSyncAsync(CancellationToken cancellationToken = default) {
    try {
      using var response = await _http.PostAsync("api/sync/wake", null, cancellationToken)
        .ConfigureAwait(false);
      return await Result.FromHttpResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result.BadRequest(ex.Message);
    }
  }

  public void Dispose() =>
    _http.Dispose();

  public static PostClientApiClient? TryCreateFromConnectionFile() {
    ApiClientPairing.TryRefreshStaleLoopbackPairing();
    var info = ApiClientPairing.TryReadUserConnection();
    var apiKey = ApiClientPairing.TryGetUserApiKey();
    if (info is null
        || string.IsNullOrWhiteSpace(info.BaseUrl)
        || string.IsNullOrWhiteSpace(info.Thumbprint)
        || string.IsNullOrWhiteSpace(apiKey))
      return null;
    return new PostClientApiClient(info, apiKey);
  }

  private async Task<Result> PostOkAsync(string url, object body, CancellationToken cancellationToken) {
    try {
      using var response = await _http.PostAsJsonAsync(url, body, Json, cancellationToken)
        .ConfigureAwait(false);
      return await Result.FromHttpResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result.BadRequest(ex.Message);
    }
  }

  private async Task<Result> PutOkAsync(string url, object body, CancellationToken cancellationToken) {
    try {
      using var response = await _http.PutAsJsonAsync(url, body, Json, cancellationToken)
        .ConfigureAwait(false);
      return await Result.FromHttpResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }
    catch (Exception ex) {
      return Result.BadRequest(ex.Message);
    }
  }

  private bool Pin(
    HttpRequestMessage request,
    X509Certificate2? certificate,
    X509Chain? chain,
    SslPolicyErrors errors) {
    if (certificate is null)
      return false;
    return string.Equals(
      certificate.Thumbprint,
      _connection.Thumbprint,
      StringComparison.OrdinalIgnoreCase);
  }
}
