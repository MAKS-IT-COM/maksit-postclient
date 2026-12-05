using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MaksIT.Results;
using MaksIT.PostClient.UI;


namespace MaksIT.PostClient.UI.ViewModels;


public partial class MainViewModel : ObservableObject, IAsyncDisposable {
  private readonly AppConfigurationService _files;
  private readonly ISecretStore _secrets;
  private readonly IMailSessionFactory _sessions;
  private readonly IMailAuthService _auth;
  private readonly ISentReceiptStore _receipts;
  private readonly MailArchiveCatalog _archive;
  private readonly MailWorkerClient _worker;
  private readonly ISemanticSearchService _semantic;
  private readonly Dictionary<string, IMailSession> _connections = new(StringComparer.OrdinalIgnoreCase);
  private readonly Dictionary<string, List<FolderRowViewModel>> _foldersByMailbox = new(StringComparer.OrdinalIgnoreCase);
  private readonly Dictionary<string, MailboxQuota> _quotaByMailbox = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _connecting = new(StringComparer.OrdinalIgnoreCase);
  private CancellationTokenSource? _work;
  private CancellationTokenSource? _readingLoad;
  private CancellationTokenSource? _folderLoad;
  private CancellationTokenSource? _search;
  private int _searchGen;
  private int _indexPause;
  private int _relocatingArchive;
  private bool _syncingList;
  private readonly HashSet<MailMessageKey> _selectedKeys = [];
  private readonly HashSet<string> _indexMailboxes = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _catalogDone = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _catalogFolders = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _rulesDone = new(StringComparer.OrdinalIgnoreCase);
  private readonly Dictionary<string, int> _rulesOffset = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<MailMessageKey> _indexSkip = [];
  private const int IndexUiChunk = 250;
  private const int IndexBodyChunk = 16;
  private const int IndexBodyLookahead = 512;
  private readonly StatusLineHold _indexHold;
  private readonly StatusLineHold _semanticHold;
  private bool _uiReady;
  private MailMessageBody? _reading;
  private MessageRowViewModel? _pendingWindow;
  private bool _syncingTree;
  private bool _suppressFolderLoad;
  private bool _screenshotSample;
  private bool _applyingProvider;
  private bool _accountSettingsOpen;
  private bool _syncingBodyKind;
  private string _bodyPreference = MailBodyKind.Html;
  private string _listSortHeader = "Date";
  private bool _listSortDescending = true;
  private OAuthTokenSet? _pendingOauth;
  private string? _pendingHubJson;
  private string? _pendingHubKind;
  private PostClientApiClient? _api;

  public ISemanticSearchService SemanticSearch =>
    _semantic;

  public bool AccountSettingsOpen {
    get => _accountSettingsOpen;
    set => _accountSettingsOpen = value;
  }

  internal bool SuppressAccountPrompt { get; set; }

  internal MailMessageBody? ScreenshotBody { get; private set; }

  [ObservableProperty]
  private MailboxAccount? selectedMailbox;

  [ObservableProperty]
  private FolderRowViewModel? selectedFolder;

  [ObservableProperty]
  private FolderNodeViewModel? selectedFolderNode;

  [ObservableProperty]
  private MessageRowViewModel? selectedMessage;

  [ObservableProperty]
  private string status = "";

  [ObservableProperty]
  private UiCopy copy = UiCopy.For(UiLanguage.En);

  [ObservableProperty]
  private string folderStats = "";

  [ObservableProperty]
  private bool isBusy;

  [ObservableProperty]
  private string editorName = "";

  [ObservableProperty]
  private string editorAddress = "";

  [ObservableProperty]
  private bool editorShareAccount;

  [ObservableProperty]
  private string editorUsername = "";

  [ObservableProperty]
  private string editorPassword = "";

  [ObservableProperty]
  private ChoiceRow editorProvider = ChoiceRow.Provider(MailProvider.Imap);

  [ObservableProperty]
  private ChoiceRow editorCertifiedKind = ChoiceRow.Certified(MailCertifiedKind.Ordinary);

  [ObservableProperty]
  private string editorGoogleClientId = "";

  [ObservableProperty]
  private string editorGoogleClientSecret = "";

  [ObservableProperty]
  private string editorMicrosoftClientId = "";

  [ObservableProperty]
  private bool showPasswordFields = true;

  [ObservableProperty]
  private bool showOAuthButtons;

  [ObservableProperty]
  private bool showGoogleSignIn;

  [ObservableProperty]
  private bool showMicrosoftSignIn;

  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ShowAuthHint))]
  private string oauthHint = "";

  public bool ShowAuthHint =>
    !string.IsNullOrWhiteSpace(OauthHint);

  [ObservableProperty]
  private ChoiceRow editorIncomingProtocol = ChoiceRow.Incoming(MailProtocol.Imap);

  [ObservableProperty]
  private ChoiceRow editorIncomingSecurity = ChoiceRow.Security(MailSecurity.Ssl);

  [ObservableProperty]
  private string editorIncomingHost = "";

  [ObservableProperty]
  private string editorStorePath = "";

  [ObservableProperty]
  private decimal editorIncomingPort = 993;

  [ObservableProperty]
  private ChoiceRow editorSmtpSecurity = ChoiceRow.Security(MailSecurity.Ssl);

  [ObservableProperty]
  private string editorSmtpHost = "";

  [ObservableProperty]
  private decimal editorSmtpPort = 465;

  [ObservableProperty]
  private string readingSubject = "";

  [ObservableProperty]
  private string readingFrom = "";

  [ObservableProperty]
  private string readingTo = "";

  [ObservableProperty]
  private string readingCc = "";

  [ObservableProperty]
  private string readingDate = "";

  [ObservableProperty]
  private string readingBody = "";

  [ObservableProperty]
  private string readingHtmlDocument = "";

  [ObservableProperty]
  private string readingSource = "";

  [ObservableProperty]
  private string readingEnvelope = "";

  [ObservableProperty]
  private bool hasReading;

  [ObservableProperty]
  private bool hasReadingCc;

  [ObservableProperty]
  private bool hasReadingEnvelope;

  [ObservableProperty]
  private bool hasReadingFiles;

  [ObservableProperty]
  private bool unwrapEnvelope;

  [ObservableProperty]
  private bool groupConversations;

  [ObservableProperty]
  private bool blockRemoteContent = true;

  private bool _allowRemoteForMessage;
  private bool _readingHasRemoteContent;

  [ObservableProperty]
  private string readingBodyKind = MailBodyKind.Html;

  [ObservableProperty]
  private string readingLayout = MailLayout.Stacked;

  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasMessageFilter))]
  private string messageFilter = "";

  public bool HasMessageFilter =>
    !string.IsNullOrEmpty(MessageFilter);

  [ObservableProperty]
  private string practiceLabel = "";

  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ShowIndexLine))]
  private string indexLine = "";

  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ShowSemanticLine))]
  private string semanticLine = "";

  [ObservableProperty]
  private string readingFattura = "";

  [ObservableProperty]
  private bool hasReadingFattura;

  public ObservableCollection<MailboxAccount> Mailboxes { get; } = [];

  public ObservableCollection<FolderRowViewModel> Folders { get; } = [];

  /// <summary>Folder tree owned by FolderPaneViewModel (mail-surface split).</summary>
  public ObservableCollection<FolderNodeViewModel> FolderTree =>
    FolderPane.FolderTree;

  /// <summary>Message rows owned by MessageListViewModel (mail-surface split).</summary>
  public ObservableCollection<MessageRowViewModel> Messages =>
    MessageList.Messages;

  public ObservableCollection<MessageRowViewModel> VisibleMessages =>
    MessageList.VisibleMessages;

  public ObservableCollection<MailFileAttachment> ReadingFiles { get; } = [];

  public List<MessageRowViewModel> SelectedMessages { get; } = [];

  public bool IsSyncingMessageList =>
    _syncingList;

  public List<FolderNodeViewModel> SelectedFolderNodes { get; } = [];

  public IReadOnlyList<ChoiceRow> IncomingProtocols =>
    ChoiceRow.IncomingProtocols;

  public IReadOnlyList<ChoiceRow> SecurityModes =>
    ChoiceRow.SecurityModes;

  public IReadOnlyList<ChoiceRow> Providers =>
    ChoiceRow.ProvidersFor(_files.Current.Features, EditorProvider.Id);

  public IReadOnlyList<ChoiceRow> CertifiedKinds =>
    ChoiceRow.CertifiedKinds;

  public ObservableCollection<ChoiceRow> ArchiveStoreChoices { get; } = [];

  [ObservableProperty]
  private ChoiceRow editorArchiveStore = new() { Id = "", Title = "" };

  public bool ShowPstFields =>
    false;

  public bool ShowServerFields =>
    !MailProvider.IsLocalBucket(EditorProvider.Id);

  public bool ShowArchiveStore =>
    ShowServerFields;

  public bool ShowCertifiedKind =>
    ShowServerFields && MailProvider.Normalize(EditorProvider.Id) == MailProvider.Imap;

  public IReadOnlyList<ChoiceRow> Languages { get; } =
    UiLanguage.All.Select(id => new ChoiceRow { Id = id, Title = UiLanguage.Title(id) }).ToList();

  public ChoiceRow SelectedLanguage {
    get => Languages.First(l => l.Id == UiLocale.Id);
    set {
      if (value is null || value.Id == UiLocale.Id)
        return;
      SetLanguage(value.Id);
    }
  }

  public bool IsEnglish =>
    UiLocale.Id == UiLanguage.En;

  public bool IsItalian =>
    UiLocale.Id == UiLanguage.It;

  public bool IsFrench =>
    UiLocale.Id == UiLanguage.Fr;

  public bool IsGerman =>
    UiLocale.Id == UiLanguage.De;

  public bool IsSpanish =>
    UiLocale.Id == UiLanguage.Es;

  public bool HtmlEngineReady { get; private set; } = true;

  public bool ShowHtmlBody =>
    HasReading && HtmlEngineReady && MailBodyKind.IsHtml(ReadingBodyKind);

  public bool ShowTextBody =>
    HasReading && (MailBodyKind.IsText(ReadingBodyKind)
      || (!HtmlEngineReady && MailBodyKind.IsHtml(ReadingBodyKind)));

  public bool ShowSourceBody =>
    HasReading && MailBodyKind.IsSource(ReadingBodyKind);

  public bool ShowFatturaBody =>
    HasReading && UseFatturaPa && MailBodyKind.IsFattura(ReadingBodyKind);

  public bool UseFascicolo =>
    FeatureGate.On(AppFeature.Fascicolo);

  public bool UseFatturaPa =>
    FeatureGate.On(AppFeature.FatturaPa);

  public bool UseEnvelopeTools =>
    FeatureGate.On(AppFeature.PecEnvelope) || FeatureGate.On(AppFeature.RemEvidence);

  public bool UseDeliveryColumn =>
    UseEnvelopeTools
    || FeatureGate.On(AppFeature.FrEvidence)
    || FeatureGate.On(AppFeature.DeEvidence)
    || FeatureGate.On(AppFeature.EsEvidence)
    || FeatureGate.On(AppFeature.ChEvidence);

  public bool UseTypeColumn =>
    UseEnvelopeTools;

  public bool ShowFatturaPaTools =>
    HasReadingFattura && UseFatturaPa;

  public bool IsHtmlKind =>
    MailBodyKind.IsHtml(ReadingBodyKind);

  public bool IsTextKind =>
    MailBodyKind.IsText(ReadingBodyKind);

  public bool IsSourceKind =>
    MailBodyKind.IsSource(ReadingBodyKind);

  public bool IsFatturaKind =>
    MailBodyKind.IsFattura(ReadingBodyKind);

  public bool IsWideLayout {
    get => MailLayout.IsWide(ReadingLayout);
    set => ReadingLayout = value ? MailLayout.Wide : MailLayout.Stacked;
  }

  public bool IsStackedLayout {
    get => MailLayout.IsStacked(ReadingLayout);
    set {
      if (value)
        ReadingLayout = MailLayout.Stacked;
      else
        OnPropertyChanged(nameof(IsStackedLayout));
    }
  }

  public string LayoutToggleLabel =>
    IsWideLayout ? Copy.ThreeColumns : Copy.ListReading;

  public event Action<ComposeViewModel>? ComposeRequested;

  public event Action<MessageWindowViewModel>? MessageWindowRequested;

  public event Action? AccountSettingsRequested;

  public event Action? FeaturesRequested;

  public event Action? ConnectionRequested;

  public event Action? IndicesRequested;

  public event Action? MessageListSelectionRestoreRequested;

  public event Action? FolderTreeSelectionRestoreRequested;

  public event Action? RulesRequested;

  public event Action? AccountSaved;

  public event Action<string, string>? NoticeRequested;

  public event Action? AboutRequested;

  public event Action? LogsRequested;

  public bool ShowIndexLine =>
    !string.IsNullOrWhiteSpace(IndexLine);

  public bool ShowSemanticLine =>
    !string.IsNullOrWhiteSpace(SemanticLine);

  public string EmptyFolderLabel {
    get {
      foreach (var node in TargetFolderNodes()) {
        if (MailRetention.IsTrash(node.Folder?.Name, node.Folder?.FullName))
          return Copy.DeleteAllItems;
      }

      return Copy.EmptyFolder;
    }
  }

  public event Func<PromptRequest, Task<string?>>? PromptRequested;

  public event Action? ExportArchiveRequested;

  public event Func<bool, Task<string?>>? PickBundleRequested;

  public event Action? ExportFascicoloRequested;

  public event Action? ImportEmlRequested;

  public event Action? ImportPstRequested;

  public event Action? AttachPstRequested;

  public event Action? CreatePstRequested;

  public event Action<string>? IdentityHubSignInRequested;

  public event Action? RetentionRequested;

  public event Func<Task<string?>>? MoveStorePathRequested;

  public event Func<Task<string?>>? PickStorePathRequested;

  public event Action? ImportThunderbirdRequested;

  public event Action<string>? PrintHtmlRequested;

  public event Action<byte[], string>? SavePdfRequested;

  public event Action<byte[], string>? SaveAttachmentsZipRequested;

  public MainViewModel(
    AppConfigurationService files,
    ISecretStore secrets,
    IMailSessionFactory sessions,
    IMailAuthService auth,
    ISentReceiptStore receipts,
    MailArchiveCatalog archive,
    MailWorkerClient worker,
    ISemanticSearchService semantic) {
    _files = files;
    _secrets = secrets;
    _sessions = sessions;
    _auth = auth;
    _receipts = receipts;
    _archive = archive;
    _worker = worker;
    _semantic = semantic;
    _indexHold = new StatusLineHold(line => IndexLine = line);
    _semanticHold = new StatusLineHold(line => SemanticLine = line);
    files.Current.EnsureDefaults();
    if (SharedMailboxStore.MergeMissing(files.Current))
      files.Save(files.Current);
    EnrollAll(files.Current);
    PstStoreUpgrade.Apply(files.MachineFiles, archive);
    files.Reload();
    LegacyArchiveUpgrade.Apply(files.Current.Mailboxes);
    archive.OpenAll(files.Current.Mailboxes);
    FeatureGate.Use(files.Current.Features);
    UiLocale.Apply(files.Current.Language);
    copy = UiLocale.Copy;
    status = copy.AddMailboxThenGet;
    unwrapEnvelope = files.Current.UnwrapEnvelope;
    groupConversations = files.Current.GroupConversations;
    blockRemoteContent = files.Current.BlockRemoteContent;
    _bodyPreference = MailBodyKind.Preference(files.Current.ReadingBodyKind);
    readingBodyKind = _bodyPreference;
    readingLayout = MailLayout.Normalize(files.Current.ReadingLayout);
    messageFilter = files.Current.Layout?.MessageFilter ?? "";
    var savedSort = files.Current.Layout?.ColumnSort;
    if (savedSort is not null && !string.IsNullOrWhiteSpace(savedSort.Header)) {
      _listSortHeader = savedSort.Header;
      _listSortDescending = string.Equals(
        savedSort.Direction,
        nameof(System.ComponentModel.ListSortDirection.Descending),
        StringComparison.OrdinalIgnoreCase);
    }

    editorGoogleClientId = files.Current.GoogleClientId;
    editorGoogleClientSecret = StoredGoogleClientSecret();
    editorMicrosoftClientId = files.Current.MicrosoftClientId;
    EnsureMailWorkspace();
    ReloadMailboxes();
    MarkExistingSyncComplete();
    semanticLine = semantic.StatusLine;
    semantic.Changed += OnSemanticChanged;
    semantic.Faulted += OnSemanticFaulted;
  }

  public void StartBackgroundWork() {
    if (_uiReady)
      return;
    _uiReady = true;
    _semantic.Start();
    StartPipeline();
    if (SelectedMailbox is not null && !AccountSettingsOpen)
      _ = ConnectAsync();
  }

  public async ValueTask DisposeAsync() {
    StopApiStatusPoll();
    StopBackfill();
    CancelAndDrop(ref _folderLoad);
    CancelAndDrop(ref _search);
    CancelAndDrop(ref _readingLoad);
    CancelAndDrop(ref _work);
    _workspace?.Dispose();
    _workspace = null;
    _semantic.Changed -= OnSemanticChanged;
    _semantic.Faulted -= OnSemanticFaulted;
    _semantic.Dispose();
    _indexHold.Dispose();
    _semanticHold.Dispose();
    foreach (var session in TakeSessions())
      await session.DisposeAsync();
    _api?.Dispose();
    _api = null;
    _archive.Dispose();
    _worker.Dispose();
  }

  private static void CancelAndDrop(ref CancellationTokenSource? source) {
    var cts = Interlocked.Exchange(ref source, null);
    if (cts is null)
      return;
    try {
      cts.Cancel();
    }
    catch (ObjectDisposedException) {
    }

    cts.Dispose();
  }

  private PostClientApiClient? ApiClient() =>
    _api ??= PostClientApiClient.TryCreateFromConnectionFile();

  private void OnSemanticFaulted(Exception exception) =>
    Dispatcher.UIThread.Post(() => ErrorDialog.Report(exception));

  private void OnSemanticChanged() =>
    Dispatcher.UIThread.Post(() => {
      var line = _semantic.StatusLine;
      if (line.Contains("ready", StringComparison.OrdinalIgnoreCase))
        line = "";
      _semanticHold.Set(line);
    });

  [RelayCommand]
  private void NewMailbox() {
    ResetNewMailboxEditor();
    AccountSettingsRequested?.Invoke();
  }

  internal void PrepareAccountEditor() {
    if (SelectedMailbox is not null)
      FillEditor(SelectedMailbox);
    else
      ResetNewMailboxEditor();

    EditorPassword = "";
    EditorGoogleClientSecret = "";
  }

  internal void ShowScreenshotSample(string? language) {
    _screenshotSample = true;
    _suppressFolderLoad = true;
    UiLocale.Apply(language);
    Copy = UiLocale.Copy;
    OnPropertyChanged(nameof(ShareAccountLocation));
    OnPropertyChanged(nameof(SelectedLanguage));
    OnPropertyChanged(nameof(IsEnglish));
    OnPropertyChanged(nameof(IsItalian));
    OnPropertyChanged(nameof(IsFrench));
    OnPropertyChanged(nameof(IsGerman));
    OnPropertyChanged(nameof(IsSpanish));
    OnPropertyChanged(nameof(LayoutToggleLabel));
    OnPropertyChanged(nameof(SecurityModes));
    OnPropertyChanged(nameof(CertifiedKinds));
    NotifyFeatures();
    MessageFilter = "";
    PracticeLabel = "";
    Status = "";

    var ada = SampleMailbox("sample-ada", "Ada Lovelace", "ada@example.com", "mail.example.com");
    var library = SampleMailbox("sample-library", "City Library", "desk@library.example", "mail.library.example");
    Mailboxes.Clear();
    Mailboxes.Add(ada);
    Mailboxes.Add(library);
    _foldersByMailbox.Clear();
    _foldersByMailbox[ada.Id] = [
      SampleFolder("INBOX", 2, 5),
      SampleFolder("Drafts", 0, 1),
      SampleFolder("Sent", 0, 4),
      SampleFolder("Trash", 0, 2),
      SampleFolder("Newsletters", 1, 3),
      SampleFolder("Projects", 0, 2)
    ];
    _foldersByMailbox[library.Id] = [
      SampleFolder("INBOX", 1, 3),
      SampleFolder("Sent", 0, 2)
    ];
    SelectedMailbox = ada;
    RebuildFolderTree();
    var inbox = Folders.FirstOrDefault(folder => MailFolderRole.Kind(folder.Name, folder.FullName) == "inbox");
    if (inbox is not null && !ReferenceEquals(SelectedFolder, inbox))
      SelectedFolder = inbox;
    PaintSampleInbox(ada, inbox?.FullName ?? "INBOX");
    FillEditor(ada);
    EditorPassword = "";
    EditorGoogleClientId = "";
    EditorGoogleClientSecret = "";
    EditorMicrosoftClientId = "";
    Status = "";
    _suppressFolderLoad = false;
    RefreshFolderStats();
    RestoreFolderTreeSelection();
    RestoreMessageGridSelection();
  }

  private void PaintSampleInbox(MailboxAccount box, string folder) {
    Messages.Clear();
    var rows = new[] {
      SampleMessage(box, folder, 1, "Grace Hopper <grace@example.com>", "Workshop notes for Friday", false, true, false, DateTimeOffset.Now.AddHours(-2)),
      SampleMessage(box, folder, 2, "City Library <desk@library.example>", "Your reserved books are ready", false, false, false, DateTimeOffset.Now.AddHours(-5)),
      SampleMessage(box, folder, 3, "Alan Turing <alan@example.com>", "Draft of the lecture", true, false, true, DateTimeOffset.Now.AddDays(-1)),
      SampleMessage(box, folder, 4, "News <news@example.com>", "October notes", true, false, false, DateTimeOffset.Now.AddDays(-2)),
      SampleMessage(box, folder, 5, "Projects <projects@example.com>", "Room 12 is booked", true, false, false, DateTimeOffset.Now.AddDays(-3))
    };
    foreach (var row in rows)
      Messages.Add(row);

    var body = new MailMessageBody {
      Header = rows[0].Header,
      To = "Ada Lovelace <ada@example.com>",
      Text = "Hello Ada,\n\nThe Friday workshop is in room 12. Bring the draft notes.\n\nGrace"
    };
    _reading = body;
    ScreenshotBody = body;
    ApplyReading(body);
    RebuildVisible();
    SetSelectedMessages([rows[0]]);
  }

  private static MailboxAccount SampleMailbox(string id, string name, string address, string host) =>
    new() {
      Id = id,
      DisplayName = name,
      Address = address,
      Username = address,
      ImapHost = host,
      SmtpHost = host,
      Provider = MailProvider.Imap,
      IncomingProtocol = MailProtocol.Imap,
      IncomingSecurity = MailSecurity.Ssl,
      SmtpSecurity = MailSecurity.Ssl
    };

  private static FolderRowViewModel SampleFolder(string fullName, int unread, int total) =>
    new() {
      FullName = fullName,
      Name = MailFolderRole.DisplayName(null, fullName),
      Unread = unread,
      Total = total
    };

  private static MessageRowViewModel SampleMessage(
    MailboxAccount box,
    string folder,
    uint id,
    string from,
    string subject,
    bool seen,
    bool flagged,
    bool attachments,
    DateTimeOffset when) =>
    new() {
      MailboxId = box.Id,
      Header = new MailMessageHeader {
        Id = id,
        Folder = folder,
        Subject = subject,
        From = from,
        Date = when,
        IsSeen = seen,
        IsFlagged = flagged,
        HasAttachments = attachments,
        Size = 24_000 + id * 1_200
      }
    };

  internal bool TrySelectMailbox(string? hint) {
    if (string.IsNullOrWhiteSpace(hint))
      return true;

    var match = Mailboxes.FirstOrDefault(box => MailboxMatches(box, hint));

    if (match is null)
      return false;

    SelectedMailbox = match;

    return true;
  }

  private static bool MailboxMatches(MailboxAccount box, string hint) =>
    box.Id.Equals(hint, StringComparison.OrdinalIgnoreCase)
    || box.Address.Equals(hint, StringComparison.OrdinalIgnoreCase)
    || box.Label.Contains(hint, StringComparison.OrdinalIgnoreCase);

  private void ResetNewMailboxEditor() {
    _pendingOauth = null;
    SelectedMailbox = null;
    EditorName = "";
    EditorAddress = "";
    EditorShareAccount = true;
    EditorUsername = "";
    EditorPassword = "";
    EditorGoogleClientId = _files.Current.GoogleClientId;
    EditorGoogleClientSecret = "";
    EditorMicrosoftClientId = _files.Current.MicrosoftClientId;
    _applyingProvider = true;
    EditorProvider = ChoiceRow.Provider(MailProvider.Imap);
    EditorCertifiedKind = ChoiceRow.Certified(MailCertifiedKind.Ordinary);
    _applyingProvider = false;
    EditorIncomingProtocol = ChoiceRow.Incoming(MailProtocol.Imap);
    EditorIncomingSecurity = ChoiceRow.Security(MailSecurity.Ssl);
    EditorIncomingHost = "";
    EditorStorePath = "";
    EditorIncomingPort = MailSecurity.DefaultIncomingPort(MailProtocol.Imap, MailSecurity.Ssl);
    EditorSmtpSecurity = ChoiceRow.Security(MailSecurity.Ssl);
    EditorSmtpHost = "";
    EditorSmtpPort = MailSecurity.DefaultSmtpPort(MailSecurity.Ssl);
    UpdateAuthUi();
  }

  [RelayCommand]
  private void OpenFeatures() =>
    FeaturesRequested?.Invoke();

  [RelayCommand]
  private void OpenConnection() =>
    ConnectionRequested?.Invoke();

  public void NotifyApiPaired() {
    _api?.Dispose();
    _api = null;
    OnPropertyChanged(nameof(ApiPortLine));
    OnPropertyChanged(nameof(ShowApiPortLine));
    // Startup connect often runs before pairing; remotes need a second pass.
    _ = ReconnectAfterApiReadyAsync();
  }

  private async Task ReconnectAfterApiReadyAsync() {
    try {
      if (SelectedMailbox is not null && !AccountSettingsOpen)
        await ConnectAsync().ConfigureAwait(false);
      else
        await ConnectIdleMailboxesAsync().ConfigureAwait(false);
    }
    catch (Exception ex) {
      await UiAsync(() => Status = ex.Message).ConfigureAwait(false);
    }
  }

  public string? ApiPortLine =>
    ApiPlacementPresentation.PortStatus(Copy);

  public bool ShowApiPortLine =>
    !string.IsNullOrWhiteSpace(ApiPortLine);

  [RelayCommand]
  private void OpenIndices() =>
    IndicesRequested?.Invoke();

  [RelayCommand]
  private void OpenRules() =>
    RulesRequested?.Invoke();

  [RelayCommand]
  private void ShowAbout() =>
    AboutRequested?.Invoke();

  [RelayCommand]
  private void ShowLogs() =>
    LogsRequested?.Invoke();

  [RelayCommand]
  private void OpenAccountSettings() {
    if (_pendingOauth is not null) {
      AccountSettingsRequested?.Invoke();
      return;
    }

    if (SelectedMailbox is null) {
      NewMailbox();
      return;
    }

    FillEditor(SelectedMailbox);
    AccountSettingsRequested?.Invoke();
  }

  [RelayCommand]
  private void SetLanguage(string? id) {
    var language = UiLanguage.Normalize(id);
    var configuration = _files.Current;
    configuration.Language = language;
    _files.Save(configuration);
    ApplyLanguage();
  }

  private void ApplyLanguage() {
    var previous = Copy;
    UiLocale.Apply(_files.Current.Language);
    Copy = UiLocale.Copy;
    OnPropertyChanged(nameof(ShareAccountLocation));
    if (string.IsNullOrWhiteSpace(Status) || Status == previous.AddMailboxThenGet)
      Status = Copy.AddMailboxThenGet;
    RelocalizeFolders();
    RefreshFolderStats();
    UpdateAuthUi();
    EditorIncomingSecurity = ChoiceRow.Security(EditorIncomingSecurity.Id);
    EditorSmtpSecurity = ChoiceRow.Security(EditorSmtpSecurity.Id);
    EditorCertifiedKind = ChoiceRow.Certified(EditorCertifiedKind.Id);
    OnPropertyChanged(nameof(SecurityModes));
    OnPropertyChanged(nameof(CertifiedKinds));
    OnPropertyChanged(nameof(SelectedLanguage));
    OnPropertyChanged(nameof(IsEnglish));
    OnPropertyChanged(nameof(IsItalian));
    OnPropertyChanged(nameof(IsFrench));
    OnPropertyChanged(nameof(IsGerman));
    OnPropertyChanged(nameof(IsSpanish));
    OnPropertyChanged(nameof(LayoutToggleLabel));
    NotifyFeatures();
    foreach (var row in Messages)
      row.RefreshMarks();
  }

  private void RelocalizeFolders() {
    foreach (var rows in _foldersByMailbox.Values) {
      foreach (var folder in rows)
        folder.Name = MailFolderRole.DisplayName(null, folder.FullName);
    }

    NotifyFolderCounts();
  }

  [RelayCommand]
  private void EditMailbox() =>
    OpenAccountSettings();

  [RelayCommand]
  private void SaveMailbox() =>
    WriteMailbox(closeSettings: true);

  private void WriteMailbox(bool closeSettings, bool pushHub = true) {
    if (ShowPstFields) {
      if (string.IsNullOrWhiteSpace(EditorStorePath) || !File.Exists(EditorStorePath.Trim())) {
        Status = Copy.PstPathRequired;
        return;
      }
    }
    else if (string.IsNullOrWhiteSpace(EditorIncomingHost) || string.IsNullOrWhiteSpace(EditorAddress)) {
      Status = "Address and incoming host are required.";
      return;
    }

    var configuration = _files.Current;
    configuration.EnsureDefaults();
    var box = MailboxToSave();
    box.Address = EditorAddress.Trim();
    // Person name only; sidebar Label adds " (on domain)" from Address.
    box.DisplayName = MailboxAccount.CleanDisplayName(EditorName, box.Address);
    box.Username = EditorUsername.Trim();
    if (ShowPstFields) {
      var path = EditorStorePath.Trim();
      box.Provider = MailProvider.Pst;
      box.IncomingProtocol = MailProtocol.Pst;
      box.StorePath = path;
      box.ImapHost = "";
      box.AuthKind = MailAuthKind.Password;
      box.CertifiedKind = MailCertifiedKind.Ordinary;
      if (string.IsNullOrWhiteSpace(box.Address))
        box.Address = Path.GetFileNameWithoutExtension(path);
      if (string.IsNullOrWhiteSpace(box.DisplayName))
        box.DisplayName = Path.GetFileName(path);
    }
    else {
      box.IncomingProtocol = EditorIncomingProtocol.Id;
      box.IncomingSecurity = EditorIncomingSecurity.Id;
      box.ImapHost = EditorIncomingHost.Trim();
      box.StorePath = "";
      box.ImapPort = EditorIncomingPort <= 0
        ? MailSecurity.DefaultIncomingPort(box.IncomingProtocol, box.IncomingSecurity)
        : (int)EditorIncomingPort;
      box.SmtpSecurity = EditorSmtpSecurity.Id;
      box.SmtpHost = string.IsNullOrWhiteSpace(EditorSmtpHost) ? EditorIncomingHost.Trim() : EditorSmtpHost.Trim();
      box.SmtpPort = EditorSmtpPort <= 0
        ? MailSecurity.DefaultSmtpPort(box.SmtpSecurity)
        : (int)EditorSmtpPort;
      box.Provider = MailProvider.Normalize(EditorProvider.Id);
      box.CertifiedKind = EditorCertifiedKind.Id;
      var nextStoreId = EditorArchiveStore?.Id ?? "";
      if (!box.ArchiveStoreId.Equals(nextStoreId, StringComparison.OrdinalIgnoreCase)) {
        var oldRoot = MailArchiveLayout.MailRoot(box, configuration.Mailboxes);
        box.ArchiveStoreId = nextStoreId;
        var newRoot = MailArchiveLayout.MailRoot(box, configuration.Mailboxes);
        if (!oldRoot.Equals(newRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(oldRoot)) {
          _worker.Call(new WorkerRequest {
            Op = "copy-store",
            Path = oldRoot,
            Dest = newRoot
          });
        }

        HoldArchive(() => {
          _archive.Close(box.Id);
          _archive.Open(box.Id, MailArchiveLayout.DatabasePath(box, configuration.Mailboxes));
        });
      }
      else
        box.ArchiveStoreId = nextStoreId;
      if (_pendingOauth is not null)
        box.AuthKind = MailAuthKind.Normalize(_pendingOauth.Provider);
      else if (MailProvider.UsesOAuth(box.Provider))
        box.AuthKind = MailAuthKind.Normalize(
          box.Provider == MailProvider.Outlook ? MailAuthKind.Microsoft : MailAuthKind.Google);
      else
        box.AuthKind = MailAuthKind.Password;
      MailProvider.Apply(box);
    }

    if (!ApplySharedLocation(configuration, box))
      return;
    if (configuration.FindMailbox(box.Id) is null)
      configuration.Mailboxes.Add(box);
    configuration.SelectedMailboxId = box.Id;
    PersistClientIds(configuration);
    PersistGoogleClientSecret();
    _files.Save(configuration);
    if (!string.IsNullOrWhiteSpace(EditorPassword))
      _secrets.Put(FileSecretStore.MailboxKey(box.Id), EditorPassword);
    string? hubJson = null;
    string? hubKind = null;
    if (_pendingOauth is not null) {
      // Hub refresh lives on the Api host only - push enrolment JSON, do not SaveTokens here.
      hubJson = _pendingHubJson;
      hubKind = _pendingHubKind ?? box.AuthKind;
      _pendingOauth = null;
      _pendingHubJson = null;
      _pendingHubKind = null;
    }

    if (!box.IsLocalStore)
      SyncMailboxSecrets(box.Id, box.Shared);
    ReloadMailboxes();
    SelectedMailbox = Mailboxes.FirstOrDefault(m => m.Id == box.Id);
    Status = "Mailbox saved. Secrets stay in the OS secret file, not settings.json.";
    if (pushHub && !string.IsNullOrWhiteSpace(hubJson))
      _ = PushHubEnrolmentAsync(box.Id, hubKind, hubJson);
    if (!closeSettings)
      return;
    AccountSettingsOpen = false;
    AccountSaved?.Invoke();
    _ = ConnectAsync();
  }

  public string ShareAccountLocation =>
    string.Format(Copy.ShareAccountHint, SharedMailPaths.Root());

  private bool ApplySharedLocation(Configuration configuration, MailboxAccount box) {
    if (box.IsLocalStore)
      return true;
    EditorShareAccount = true;
    var central = SharedMailPaths.AccountDirectory(box.Id);
    var current = File.Exists(SharedMailPaths.AccountFile(box.Id))
      ? central
      : MailArchiveLayout.MailRoot(box, configuration.Mailboxes);
    var moving = !current.Equals(central, StringComparison.OrdinalIgnoreCase);
    if (!moving)
      return PlaceShared(configuration, box, current, reopen: _archive.TryGet(box.Id) is null);
    return HoldArchive(() => {
      _archive.Close(box.Id);
      return PlaceShared(configuration, box, current, reopen: true);
    });
  }

  private bool PlaceShared(
    Configuration configuration,
    MailboxAccount box,
    string privateRoot,
    bool reopen) {
    var placed = SharedMailboxStore.Place(box, shared: true, privateRoot);
    if (!placed.IsSuccess) {
      Status = string.Join(" ", placed.Messages);
      if (reopen)
        _archive.Open(box.Id, MailArchiveLayout.DatabasePath(box, configuration.Mailboxes));
      return false;
    }

    box.Shared = true;
    box.ArchiveStoreId = "";
    if (reopen)
      _archive.Open(box.Id, MailArchiveLayout.DatabasePath(box, configuration.Mailboxes));
    return true;
  }

  private void HoldArchive(Action work) =>
    HoldArchive(() => {
      work();
      return 0;
    });

  private T HoldArchive<T>(Func<T> work) {
    Interlocked.Increment(ref _relocatingArchive);
    try {
      return work();
    }
    finally {
      Interlocked.Decrement(ref _relocatingArchive);
    }
  }

  private void EnrollAll(Configuration configuration) {
    foreach (var box in configuration.Mailboxes) {
      if (box.IsLocalStore)
        continue;
      var central = SharedMailPaths.AccountDirectory(box.Id);
      var current = File.Exists(SharedMailPaths.AccountFile(box.Id))
        ? central
        : MailArchiveLayout.MailRoot(box, configuration.Mailboxes);
      if (!SharedMailboxStore.Place(box, shared: true, current).IsSuccess)
        continue;
      box.Shared = true;
      SyncMailboxSecrets(box.Id, shared: true);
    }
  }

  private void SyncMailboxSecrets(string mailboxId, bool shared) {
    var moved = shared
      ? PublishMailboxSecrets(mailboxId)
      : WithdrawMailboxSecrets(mailboxId);
    if (!moved.IsSuccess)
      Status = string.Join(" ", moved.Messages);
  }

  private Result PublishMailboxSecrets(string mailboxId) =>
    _secrets is LayeredSecretStore layered
      ? layered.PublishMailbox(mailboxId)
      : SharedSecretStore.PublishMailbox(_secrets, mailboxId);

  private Result WithdrawMailboxSecrets(string mailboxId) =>
    _secrets is LayeredSecretStore layered
      ? layered.WithdrawMailbox(mailboxId)
      : SharedSecretStore.WithdrawMailbox(_secrets, mailboxId);

  [RelayCommand]
  private async Task RemoveMailboxAsync() {
    if (SelectedMailbox is null)
      return;
    await RemoveMailboxCoreAsync(SelectedMailbox.Id);
    Status = "Mailbox removed.";
  }

  [RelayCommand(CanExecute = nameof(CanDetachPst))]
  private async Task DetachPstAsync() {
    var box = SelectedFolderNode?.Mailbox;
    if (box is null || !box.IsLocalStore)
      return;
    var label = box.Label;
    await RemoveMailboxCoreAsync(box.Id);
    Status = string.Format(Copy.DetachStoreDone, label);
  }

  private bool CanDetachPst() =>
    ShowDetachPst;

  private async Task RemoveMailboxCoreAsync(string id) {
    var configuration = _files.Current;
    var box = configuration.Mailboxes.FirstOrDefault(m =>
      m.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    var local = box?.IsLocalStore == true;
    configuration.Mailboxes.RemoveAll(m => m.Id == id);
    if (configuration.SelectedMailboxId == id)
      configuration.SelectedMailboxId = configuration.Mailboxes.FirstOrDefault()?.Id;
    foreach (var rule in configuration.Rules ?? []) {
      if (rule.MailboxId.Equals(id, StringComparison.OrdinalIgnoreCase))
        rule.MailboxId = "";
      if (rule.FolderMailboxId.Equals(id, StringComparison.OrdinalIgnoreCase))
        rule.FolderMailboxId = "";
    }

    _files.Save(configuration);
    if (local) {
      // Local archives: secrets live in this profile.
      _secrets.Delete(FileSecretStore.MailboxKey(id));
      _auth.DeleteTokens(id);
    }
    else if (_secrets is LayeredSecretStore layered) {
      // Server Hub refresh lives in ProgramData; do not wipe machine oauth from the UI.
      layered.DiscardUserOauth(id);
    }

    _archive.Close(id);
    await DisconnectMailboxAsync(id);
    ReloadMailboxes();
    AccountSaved?.Invoke();
  }

  [RelayCommand(CanExecute = nameof(CanGetMessages))]
  private async Task GetMessagesAsync() {
    if (SelectedMailbox is { IsLocalStore: true })
      return;
    if (ActiveSession is { IsConnected: true })
      await RefreshAsync();
    else
      await ConnectAsync();
    var api = ApiClient();
    if (api is not null)
      _ = await api.WakeSyncAsync();
    await RunRetentionAsync();
  }

  [RelayCommand(CanExecute = nameof(CanConnect))]
  private async Task ConnectAsync() {
    if (SelectedMailbox is null)
      return;
    var box = SelectedMailbox;
    if (SessionFor(box) is not { IsConnected: true }) {
      var password = PasswordFor(box);
      var oauth = MailAuthKind.IsOAuth(box.AuthKind);
      // Folder stores need no password. PST may; remote IMAP/SMTP use Api secrets / OAuth.
      if (box.IsPstStore && string.IsNullOrWhiteSpace(password) && !oauth) {
        Status = "Enter the password once in Account Settings, then Get Messages.";
        if (!AccountSettingsOpen && !SuppressAccountPrompt) {
          FillEditor(box);
          AccountSettingsRequested?.Invoke();
        }
        return;
      }

      await RunAsync(Copy.Connecting, async token => {
        var ok = await ConnectMailboxCoreAsync(box, password, token);
        if (!ok)
          return;
        if (box.IsPstStore
            && !string.IsNullOrWhiteSpace(EditorPassword)
            && SelectedMailbox?.Id == box.Id)
          _secrets.Put(FileSecretStore.MailboxKey(box.Id), EditorPassword);
        var configuration = _files.Current;
        configuration.SelectedMailboxId = box.Id;
        _files.Save(configuration);
        Status = box.IsLocalStore
          ? "Connected to " + box.Label + "."
          : "Opened " + box.Label + " via Postclient Api.";
      });
    }
    else {
      SyncFoldersCollection(box);
      RebuildFolderTree();
    }

    _ = ConnectIdleMailboxesAsync();
  }

  [RelayCommand]
  private async Task RefreshAsync() {
    if (SelectedFolder is null)
      return;
    if (IsAllEmailsFolder(SelectedFolder)) {
      KickAllEmailsLoad();
      return;
    }

    var api = ApiClient();
    if (api is not null && SelectedMailbox is { IsLocalStore: false })
      _ = await api.WakeSyncAsync().ConfigureAwait(true);
    await UiAsync(() => {
      Status = Copy.GettingMessages;
      OpenFolderViaWorkspace(SelectedMailbox, SelectedFolder.FullName);
    }).ConfigureAwait(true);
  }

  [RelayCommand]
  private void OpenArchiveFolder() {
    try {
      var path = ArchiveFolderForUi();
      Directory.CreateDirectory(path);
      Process.Start(new ProcessStartInfo {
        FileName = path,
        UseShellExecute = true
      });
    }
    catch (Exception ex) {
      Status = ex.Message;
    }
  }

  [RelayCommand(CanExecute = nameof(CanExportLocalArchive))]
  private void ExportArchive() =>
    ExportArchiveRequested?.Invoke();

  public void ExportArchiveTo(string destDir) {
    try {
      _archive.Checkpoint();
      var box = SelectedFolderNode?.Mailbox ?? SelectedMailbox;
      if (box is { IsLocalStore: true }) {
        var root = MailArchiveLayout.MailRoot(box, _files.Current.Mailboxes);
        if (!Directory.Exists(root)) {
          Status = "Local store folder is missing.";
          return;
        }

        CopyTree(root, destDir);
        Status = "Exported local store to " + destDir + ".";
        return;
      }

      Status = Copy.LocalArchiveOnly;
    }
    catch (Exception ex) {
      Status = ex.Message;
    }
  }

  private string ArchiveFolderForUi() {
    var box = SelectedFolderNode?.Mailbox ?? SelectedMailbox;
    if (box is { IsLocalStore: true }) {
      var root = MailArchiveLayout.MailRoot(box, _files.Current.Mailboxes);
      if (!string.IsNullOrWhiteSpace(root))
        return root;
    }

    if (box is { IsLocalStore: false })
      return SharedMailPaths.AccountDirectory(box.Id);
    AppPaths.EnsureDirectories();
    return AppPaths.DataDirectory();
  }

  private static void CopyTree(string source, string dest) {
    Directory.CreateDirectory(dest);
    foreach (var file in Directory.EnumerateFiles(source))
      File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: true);
    foreach (var child in Directory.EnumerateDirectories(source))
      CopyTree(child, Path.Combine(dest, Path.GetFileName(child)));
  }

  private bool CanMigrate() =>
    !IsBusy;

  [RelayCommand(CanExecute = nameof(CanMigrate))]
  private Task CreateClientBundleAsync() =>
    CreateBundleAsync(MigrationKind.Client);

  [RelayCommand(CanExecute = nameof(CanMigrate))]
  private Task CreateServerBundleAsync() =>
    CreateBundleAsync(MigrationKind.Server);

  private async Task CreateBundleAsync(MigrationKind kind) {
    if (PromptRequested is null || PickBundleRequested is null)
      return;
    var pass = await PromptRequested(new PromptRequest {
      Title = Copy.EasyMigration,
      Message = kind == MigrationKind.Server
        ? Copy.EasyMigrationPassphraseServer
        : Copy.EasyMigrationPassphraseClient,
      Password = true,
      RepeatPassword = true,
      RepeatMessage = Copy.EasyMigrationConfirmPassphrase,
      RequiredMessage = Copy.EasyMigrationPassphraseRequired,
      MismatchMessage = Copy.EasyMigrationPassphraseMismatch
    });
    if (string.IsNullOrWhiteSpace(pass))
      return;

    var path = await PickBundleRequested(true);
    if (string.IsNullOrWhiteSpace(path))
      return;
    var layout = EasyMigration.LayoutFor(kind);
    await RunMigrationAsync(
      () => EasyMigration.Create(layout, path, pass),
      restored: false,
      path,
      kind);
  }

  [RelayCommand(CanExecute = nameof(CanMigrate))]
  private async Task OpenBundleAsync() {
    if (PromptRequested is null || PickBundleRequested is null)
      return;
    var path = await PickBundleRequested(false);
    if (string.IsNullOrWhiteSpace(path))
      return;
    var pass = await PromptRequested(new PromptRequest {
      Title = Copy.EasyMigration,
      Message = Copy.EasyMigrationUnlock,
      Password = true
    });
    if (pass is null)
      return;
    if (string.IsNullOrWhiteSpace(pass)) {
      Status = Copy.EasyMigrationPassphraseRequired;
      return;
    }

    var peeked = await Task.Run(() => EasyMigration.PeekKind(path, pass));
    if (!peeked.IsSuccess) {
      Status = MigrationFailure(peeked);
      return;
    }

    var kind = peeked.Value;
    var layout = EasyMigration.LayoutFor(kind);
    if (EasyMigration.HasExistingData(layout)) {
      var accepted = await PromptRequested(new PromptRequest {
        Title = Copy.EasyMigration,
        Message = kind switch {
          MigrationKind.Client => Copy.EasyMigrationReplaceClient,
          MigrationKind.Server => Copy.EasyMigrationReplaceServer,
          _ => Copy.EasyMigrationReplace
        },
        ConfirmOnly = true,
        ConfirmLabel = Copy.Ok
      });
      if (accepted is null)
        return;
    }

    await DropSessionsAsync();
    await RunMigrationAsync(
      () => EasyMigration.Restore(path, pass, layout),
      restored: true,
      path,
      kind);
  }

  private async Task RunMigrationAsync(Func<Result> work, bool restored, string path, MigrationKind kind) {
    IsBusy = true;
    Result result;
    try {
      result = await Task.Run(() => {
        ReleaseMigrationLocks();
        return work();
      });
    }
    catch (Exception ex) {
      result = Result.UnprocessableEntity(ex.Message);
    }
    finally {
      if (restored)
        ReloadAfterRestore();
      else
        ReopenArchives();
      IsBusy = false;
    }

    if (!result.IsSuccess) {
      Status = MigrationFailure(result);
      return;
    }

    Status = restored
      ? kind switch {
        MigrationKind.Client => Copy.EasyMigrationRestoredClient,
        MigrationKind.Server => Copy.EasyMigrationRestoredServer,
        _ => Copy.EasyMigrationRestored
      }
      : string.Format(Copy.EasyMigrationCreated, path);
  }

  private void ReleaseMigrationLocks() {
    _archive.Checkpoint();
    _worker.Release();
    _archive.Release();
    _semantic.ReleaseModel();
  }

  private void ReopenArchives() {
    _archive.OpenAll(_files.Current.Mailboxes);
    _semantic.ResumeModel();
  }

  private void ReloadAfterRestore() {
    var configuration = _files.Reload();
    if (SharedMailboxStore.MergeMissing(configuration))
      _files.Save(configuration);
    FeatureGate.Use(configuration.Features);
    UiLocale.Apply(configuration.Language);
    Copy = UiLocale.Copy;
    EnrollAll(configuration);
    _archive.OpenAll(configuration.Mailboxes);
    _semantic.ResumeModel();
    _suppressFolderLoad = true;
    Messages.Clear();
    VisibleMessages.Clear();
    SelectedMessages.Clear();
    _selectedKeys.Clear();
    SelectedMessage = null;
    ClearReading();
    _suppressFolderLoad = false;
    ReloadMailboxes();
  }

  private async Task DropSessionsAsync() {
    _folderLoad?.Cancel();
    _search?.Cancel();
    _readingLoad?.Cancel();
    _work?.Cancel();
    foreach (var session in TakeSessions())
      await session.DisposeAsync();
  }

  private string MigrationFailure(Result result) {
    var text = string.Join(" ", result.Messages);
    if (text.Contains(EasyMigration.WrongPassphrase, StringComparison.Ordinal))
      return Copy.EasyMigrationWrongPassphrase;
    if (text.Contains(EasyMigration.Locked, StringComparison.Ordinal))
      return Copy.EasyMigrationLocked;
    return text;
  }

  [RelayCommand]
  private void ExportFascicolo() =>
    ExportFascicoloRequested?.Invoke();

  [RelayCommand(CanExecute = nameof(HasOpenMessage))]
  private void PrintMessage() {
    if (_reading is null)
      return;
    var html = MessagePrint.Html(_reading, UnwrapEnvelope);
    var path = Path.Combine(Path.GetTempPath(), "postclient-print.html");
    File.WriteAllText(path, html);
    PrintHtmlRequested?.Invoke(path);
  }

  [RelayCommand(CanExecute = nameof(HasOpenMessage))]
  private void SaveMessagePdf() {
    if (_reading is null)
      return;
    SavePdfRequested?.Invoke(MessagePrint.Pdf(_reading, UnwrapEnvelope), MessagePrint.EmlFileName(_reading.Header) + ".pdf");
  }

  [RelayCommand(CanExecute = nameof(HasReadingAttachments))]
  private void SaveAttachmentsZip() {
    if (ReadingFiles.Count == 0)
      return;
    var name = AttachmentZip.SuggestedName(_reading?.Header.Subject);
    SaveAttachmentsZipRequested?.Invoke(AttachmentZip.FromFiles(ReadingFiles), name);
    Status = "Save the ZIP on this PC — originals stay in the message.";
  }

  private bool HasReadingAttachments() =>
    HasReadingFiles;

  [RelayCommand(CanExecute = nameof(CanImportIntoLocalStore))]
  private void ImportEml() =>
    ImportEmlRequested?.Invoke();

  [RelayCommand]
  private void ImportPst() =>
    ImportPstRequested?.Invoke();

  [RelayCommand]
  private void AttachPst() =>
    AttachPstRequested?.Invoke();

  [RelayCommand]
  private void CreatePst() =>
    CreatePstRequested?.Invoke();

  [RelayCommand(CanExecute = nameof(CanMoveSelectedStore))]
  private async Task MoveStoreAsync() {
    if (MoveStorePathRequested is null)
      return;
    var path = await MoveStorePathRequested();
    if (!string.IsNullOrWhiteSpace(path))
      await MoveStorePathAsync(path);
  }

  [RelayCommand(CanExecute = nameof(CanImportIntoLocalStore))]
  private void ImportThunderbird() =>
    ImportThunderbirdRequested?.Invoke();

  [RelayCommand]
  private void OpenRetention() =>
    RetentionRequested?.Invoke();

  public async Task<string> RunServerIndexPassAsync() {
    var api = ApiClient();
    if (api is null || !Mailboxes.Any(box => !box.IsLocalStore))
      return "No server mailboxes for Api indexing.";
    var pass = await api.RunPassAsync().ConfigureAwait(false);
    var line = PassStatusLine(
      pass,
      "Server sync, rules, and indexing ran on Postclient Api.");
    await Dispatcher.UIThread.InvokeAsync(() => Status = line);
    return line;
  }

  public Task RunRetentionAsync() =>
    RunRetentionAsync(MailPolicyScope.Server);

  public async Task RunRetentionAsync(MailPolicyScope scope) {
    if (scope == MailPolicyScope.Server) {
      var api = ApiClient();
      if (api is not null && Mailboxes.Any(box => !box.IsLocalStore)) {
        var pass = await api.RunPassAsync().ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(() => {
          Status = PassStatusLine(pass, "Retention and sync ran on Postclient Api.");
        });
      }
      else {
        await Dispatcher.UIThread.InvokeAsync(() => {
          Status = "No server mailboxes for Api retention.";
        });
      }
    }
    else if (Mailboxes.Any(box => box.IsLocalStore)) {
      var result = await Task.Run(() => _worker.Call(new WorkerRequest { Op = "retention" }))
        .ConfigureAwait(false);
      await Dispatcher.UIThread.InvokeAsync(() => {
        Status = result.Ok
          ? "Retention processed " + (result.Value ?? "0") + " local messages."
          : result.Error ?? "Local retention failed.";
      });
    }
    else {
      await Dispatcher.UIThread.InvokeAsync(() => {
        Status = "No local archives for client retention.";
      });
    }

    await UiAsync(RefreshOpenList).ConfigureAwait(true);
  }

  [RelayCommand]
  private void ApplyPracticeLabel() {
    if (SelectedMailbox is null || SelectedFolder is null || PracticeLabel.Trim().Length == 0)
      return;
    var name = PracticeLabel.Trim();
    foreach (var row in TargetRows()) {
      _archive.AddLabel(SelectedMailbox.Id, row.Header.Folder, row.Header.Id, name);
      var labels = string.IsNullOrWhiteSpace(row.Header.Labels)
        ? name
        : row.Header.Labels + ", " + name;
      row.Header.Labels = labels;
      row.RefreshMarks();
    }

    Status = "Label “" + name + "” stays on this PC — not a shared studio table.";
    RebuildVisible();
  }

  private bool HasOpenMessage() =>
    _reading is not null;

  public async Task ExportFascicoloToAsync(string destDir) {
    if (SelectedMailbox is null)
      return;
    Directory.CreateDirectory(destDir);
    var rows = TargetRows();
    if (rows.Count == 0 && SelectedMessage is not null)
      rows = [SelectedMessage];
    var copied = 0;
    var index = new List<string>();
    foreach (var row in rows) {
      var eml = _archive.EmlPath(SelectedMailbox.Id, row.Header.Folder, row.Header.Id);
      if (string.IsNullOrWhiteSpace(eml) || !File.Exists(eml)) {
        if (_reading is { } body && body.Header.Id == row.Header.Id && body.RawEml.Length > 0) {
          eml = Path.Combine(destDir, MessagePrint.EmlFileName(row.Header));
          await File.WriteAllBytesAsync(eml, body.RawEml);
        }
        else
          continue;
      }
      else {
        var dest = Path.Combine(destDir, MessagePrint.EmlFileName(row.Header));
        File.Copy(eml, dest, overwrite: true);
        eml = dest;
      }

      copied++;
      index.Add(row.Header.Date.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + "  " + row.Header.Subject);
    }

    if (_reading is not null)
      await File.WriteAllBytesAsync(Path.Combine(destDir, "messaggio.pdf"), MessagePrint.Pdf(_reading, UnwrapEnvelope));
    await File.WriteAllLinesAsync(Path.Combine(destDir, "index.txt"), index);
    Status = "Fascicolo: " + copied + " .eml in " + destDir + " (this PC only).";
  }

  public async Task ImportEmlPathsAsync(IReadOnlyList<string> paths) {
    if (!CanImportIntoLocalStore()) {
      Status = Copy.LocalArchiveOnly;
      return;
    }

    var folder = SelectedFolder?.FullName ?? "Imported";
    var import = new LocalMailImport(_archive);
    var count = await import.ImportEmlFilesAsync(
      SelectedMailbox!.Id,
      folder,
      paths,
      ActiveSession,
      UnwrapEnvelope,
      CancellationToken.None,
      ActiveRules(),
      FoldersForRules(SelectedMailbox.Id));
    Status = "Imported " + count + " .eml into " + folder + ".";
    RefreshOpenList();
  }

  public async Task ImportPstPathAsync(string path, string? storeDirectory = null) {
    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
      return;
    var dest = string.IsNullOrWhiteSpace(storeDirectory)
      ? AppPaths.ProposedStoreDirectory(path)
      : storeDirectory;
    Directory.CreateDirectory(dest);
    var sidecar = LocalStoreSidecar.TryRead(dest);
    var configuration = _files.Current;
    configuration.EnsureDefaults();
    MailboxAccount box;
    if (sidecar is not null) {
      box = configuration.FindMailbox(sidecar.Id)
        ?? new MailboxAccount {
          Id = sidecar.Id,
          DisplayName = sidecar.Name,
          Address = sidecar.Name,
          StorePath = dest,
          IncomingProtocol = MailProtocol.Store,
          Provider = MailProvider.Store
        };
      box.StorePath = dest;
      if (configuration.FindMailbox(box.Id) is null)
        configuration.Mailboxes.Add(box);
    }
    else {
      box = new MailboxAccount {
        DisplayName = Path.GetFileNameWithoutExtension(path),
        Address = Path.GetFileNameWithoutExtension(path),
        StorePath = dest,
        IncomingProtocol = MailProtocol.Store,
        Provider = MailProvider.Store
      };
      LocalStoreSidecar.Write(dest, box.Id, box.Label);
      MailArchiveLayout.EnsureSystemFolders(dest);
      configuration.Mailboxes.Add(box);
    }

    configuration.SelectedMailboxId = box.Id;
    _files.Save(configuration);
    _archive.Open(box.Id, MailArchiveLayout.DatabasePath(box, configuration.Mailboxes));
    ReloadMailboxes();
    SelectedMailbox = Mailboxes.FirstOrDefault(m => m.Id == box.Id);
    Status = "Importing PST…";
    var result = await Task.Run(() => _worker.Call(new WorkerRequest {
      Op = "import-pst",
      MailboxId = box.Id,
      Path = path
    })).ConfigureAwait(false);
    await Dispatcher.UIThread.InvokeAsync(() => {
      Status = result.Ok
        ? "Imported " + result.Value + " messages from PST into " + box.Label + "."
        : result.Error ?? "PST import failed.";
      RefreshOpenList();
    });
  }

  public async Task AttachStorePathAsync(string path) {
    if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) {
      Status = Copy.PstPathRequired;
      return;
    }

    var sidecar = LocalStoreSidecar.TryRead(path);
    if (sidecar is null) {
      Status = "Folder is not a Postclient store (missing postclient.store.json).";
      return;
    }

    var configuration = _files.Current;
    configuration.EnsureDefaults();
    var existing = configuration.FindMailbox(sidecar.Id);
    var box = existing ?? new MailboxAccount {
      Id = sidecar.Id,
      DisplayName = string.IsNullOrWhiteSpace(sidecar.Name) ? Path.GetFileName(path) : sidecar.Name,
      Address = sidecar.Name,
      StorePath = path,
      IncomingProtocol = MailProtocol.Store,
      Provider = MailProvider.Store
    };
    box.StorePath = path;
    box.IncomingProtocol = MailProtocol.Store;
    box.Provider = MailProvider.Store;
    if (existing is null)
      configuration.Mailboxes.Add(box);
    configuration.SelectedMailboxId = box.Id;
    _files.Save(configuration);
    _archive.Open(box.Id, MailArchiveLayout.DatabasePath(box, configuration.Mailboxes));
    ReloadMailboxes();
    SelectedMailbox = Mailboxes.FirstOrDefault(m => m.Id == box.Id);
    Status = string.Format(Copy.AttachStoreDone, box.Label);
    await ConnectAsync();
  }

  public Task AttachPstPathAsync(string path) =>
    AttachStorePathAsync(path);

  public async Task CreateStorePathAsync(string path) {
    if (string.IsNullOrWhiteSpace(path))
      return;
    Directory.CreateDirectory(path);
    var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
    if (string.IsNullOrWhiteSpace(name))
      name = "Mail";
    var box = new MailboxAccount {
      DisplayName = name,
      Address = name,
      StorePath = path,
      IncomingProtocol = MailProtocol.Store,
      Provider = MailProvider.Store
    };
    LocalStoreSidecar.Write(path, box.Id, name);
    MailArchiveLayout.EnsureSystemFolders(path);
    var configuration = _files.Current;
    configuration.EnsureDefaults();
    configuration.Mailboxes.Add(box);
    configuration.SelectedMailboxId = box.Id;
    _files.Save(configuration);
    _archive.Open(box.Id, MailArchiveLayout.DatabasePath(box, configuration.Mailboxes));
    ReloadMailboxes();
    SelectedMailbox = Mailboxes.FirstOrDefault(m => m.Id == box.Id);
    Status = string.Format(Copy.CreateStoreDone, box.Label);
    await ConnectAsync();
  }

  public Task CreatePstPathAsync(string path) =>
    CreateStorePathAsync(path);

  public async Task MoveStorePathAsync(string dest) {
    var box = SelectedFolderNode?.Mailbox ?? SelectedMailbox;
    if (box is null || !box.IsLocalStore || string.IsNullOrWhiteSpace(box.StorePath))
      return;
    var source = box.StorePath;
    if (string.IsNullOrWhiteSpace(dest) || dest.Equals(source, StringComparison.OrdinalIgnoreCase))
      return;
    Status = "Moving store…";
    var result = await Task.Run(() => _worker.Call(new WorkerRequest {
      Op = "copy-store",
      Path = source,
      Dest = dest
    })).ConfigureAwait(false);
    if (!result.Ok) {
      Status = result.Error ?? "Move store failed.";
      return;
    }

    try {
      Directory.Delete(source, recursive: true);
    }
    catch {
    }

    box.StorePath = dest;
    _files.Save(_files.Current);
    _archive.Open(box.Id, MailArchiveLayout.DatabasePath(box, _files.Current.Mailboxes));
    ReloadMailboxes();
    Status = string.Format(Copy.MoveStoreDone, box.Label);
  }

  public async Task ImportThunderbirdAsync() {
    if (!CanImportIntoLocalStore()) {
      Status = Copy.LocalArchiveOnly;
      return;
    }

    var import = new LocalMailImport(_archive);
    var count = await import.ImportThunderbirdAsync(
      SelectedMailbox!.Id,
      ActiveSession,
      UnwrapEnvelope,
      CancellationToken.None,
      ActiveRules(),
      FoldersForRules(SelectedMailbox.Id));
    Status = count == 0
      ? "No Thunderbird mbox files found."
      : "Imported " + count + " messages from Thunderbird.";
    RefreshOpenList();
  }

  [RelayCommand(CanExecute = nameof(CanStartCompose))]
  private void StartCompose() =>
    OpenCompose("Write: " + (SelectedMailbox?.Address ?? ""), null, null, "", "");

  [RelayCommand(CanExecute = nameof(CanReply))]
  private void Reply() {
    OpenCompose(
      "Reply",
      Recipients(ReadingFrom),
      null,
      ReplySubject(),
      QuotedBody());
  }

  [RelayCommand(CanExecute = nameof(CanReply))]
  private void ReplyAll() {
    var self = SelectedMailbox?.Address ?? "";
    var to = DistinctRecipients(Recipients(ReadingFrom).Concat(Recipients(ReadingTo)), self);
    var toSet = new HashSet<string>(to.Select(r => r.Address), StringComparer.OrdinalIgnoreCase);
    var cc = DistinctRecipients(Recipients(ReadingCc), self)
      .Where(r => !toSet.Contains(r.Address))
      .ToList();
    OpenCompose("Reply All", to, cc, ReplySubject(), QuotedBody());
  }

  [RelayCommand(CanExecute = nameof(CanReply))]
  private void Forward() {
    var subject = SelectedMessage is null
      ? ""
      : (SelectedMessage.Header.Subject.StartsWith("Fwd:", StringComparison.OrdinalIgnoreCase)
        ? SelectedMessage.Header.Subject
        : "Fwd: " + SelectedMessage.Header.Subject);
    OpenCompose("Forward", null, null, subject, QuotedBody());
  }

  [RelayCommand(CanExecute = nameof(CanReply))]
  private void OpenMessageWindow(MessageRowViewModel? row) {
    row ??= SelectedMessage;
    if (row is null)
      return;
    if (IsLoadedBody(row.Header) && _reading is not null) {
      if (!row.Header.IsSeen)
        _ = MarkOpenedReadAsync(row.Header);
      ShowMessageWindow(_reading);
      return;
    }

    _pendingWindow = row;
    if (!ReferenceEquals(SelectedMessage, row))
      SelectedMessage = row;
  }

  [RelayCommand(CanExecute = nameof(CanSignIn))]
  private async Task SignInGoogleAsync() =>
    await SignInProviderAsync(MailAuthKind.Google);

  [RelayCommand(CanExecute = nameof(CanSignIn))]
  private async Task SignInMicrosoftAsync() =>
    await SignInProviderAsync(MailAuthKind.Microsoft);

  public void SetSelectedMessages(IEnumerable<MessageRowViewModel> rows) {
    var current = SelectedMessage;
    var live = MailMessageList.Resolve(
      rows.Select(row => row.Key),
      VisibleMessages,
      row => row.Key);
    SelectedMessages.Clear();
    _selectedKeys.Clear();
    foreach (var row in live) {
      SelectedMessages.Add(row);
      _selectedKeys.Add(row.Key);
    }

    SelectedMessage = MailMessageList.Live(SelectedMessages, current, row => row.Key);
    NotifyMessageCommands();
  }

  public bool IsMessageSelected(MessageRowViewModel row) =>
    VisibleMessages.Any(item => item.Key == row.Key)
    && (_selectedKeys.Contains(row.Key) || SelectedMessage?.Key == row.Key);

  public IReadOnlyList<MessageRowViewModel> VisibleSelectedMessages() =>
    MailMessageList.Resolve(
      _selectedKeys.Count > 0 ? _selectedKeys : SelectedMessage is { } one ? [one.Key] : [],
      VisibleMessages,
      row => row.Key);

  public void RestoreMessageGridSelection() =>
    MessageListSelectionRestoreRequested?.Invoke();

  public void RestoreFolderTreeSelection() =>
    FolderTreeSelectionRestoreRequested?.Invoke();

  public void SetSelectedFolders(IEnumerable<FolderNodeViewModel> nodes, FolderNodeViewModel? primary) {
    SelectedFolderNodes.Clear();
    foreach (var node in nodes)
      SelectedFolderNodes.Add(node);
    if (primary is not null && !SelectedFolderNodes.Contains(primary))
      SelectedFolderNodes.Insert(0, primary);
    if (primary is not null)
      SelectedFolderNode = primary;
    else if (SelectedFolderNodes.Count > 0
        && (SelectedFolderNode is null || !SelectedFolderNodes.Contains(SelectedFolderNode)))
      SelectedFolderNode = SelectedFolderNodes[0];
    RefreshFolderMenu();
  }

  public void RefreshFolderMenu() =>
    NotifyFolderCommands();

  public void RefreshMessageMenu() =>
    NotifyMessageCommands();

  public IReadOnlyList<uint> DragMessageIds(MessageRowViewModel source) {
    if (!IsMessageSelected(source))
      return [source.Header.Id];
    // One packed folder/mailbox only - keep the drag group coherent for CanDrop/Move.
    var rows = TargetRows()
      .Where(row =>
        row.MailboxId.Equals(source.MailboxId, StringComparison.OrdinalIgnoreCase)
        && row.Header.Folder.Equals(source.Header.Folder, StringComparison.OrdinalIgnoreCase))
      .ToList();
    if (rows.Count == 0)
      return [source.Header.Id];
    return rows.Select(row => row.Header.Id).ToList();
  }

  public IReadOnlyList<string> DragFolderNames(FolderNodeViewModel source) {
    var boxId = source.Mailbox?.Id ?? "";
    var names = SelectedFolderNodes
      .Where(node =>
        node.Mailbox?.Id.Equals(boxId, StringComparison.OrdinalIgnoreCase) == true
        && node.Folder is not null
        && MailFolderRole.IsCustom(node.Folder.Name, node.Folder.FullName))
      .Select(node => node.Folder!.FullName)
      .ToList();
    if (source.Folder is { } folder
        && MailFolderRole.IsCustom(folder.Name, folder.FullName)
        && names.All(name => !name.Equals(folder.FullName, StringComparison.OrdinalIgnoreCase)))
      names.Insert(0, folder.FullName);
    if (names.Count == 0)
      return [];
    return MailSelection.Roots(names.Select(name => (boxId, name)))
      .Select(item => item.Folder)
      .ToList();
  }

  [RelayCommand(CanExecute = nameof(CanOrganize))]
  private async Task MarkSpamAsync() {
    var rows = TargetRows();
    if (rows.Count == 0)
      return;
    foreach (var row in rows)
      _archive.MarkSpam(row.MailboxId, row.Header.Folder, row.Header.Id, EmbeddingModelSpec.Id);
    var moved = false;
    foreach (var group in rows.GroupBy(row => row.MailboxId, StringComparer.OrdinalIgnoreCase)) {
      var box = MailboxById(group.Key) ?? SelectedMailbox;
      if (box is null)
        continue;
      var junk = JunkFolder(box);
      if (string.IsNullOrWhiteSpace(junk))
        continue;
      moved = true;
      await MoveRowsAsync(group.ToList(), junk);
    }

    if (!moved) {
      Status = Copy.SpamNoJunk;
      PaintSpam(rows);
    }
  }

  [RelayCommand(CanExecute = nameof(CanOrganize))]
  private async Task MarkNotSpamAsync() {
    var rows = TargetRows();
    if (rows.Count == 0)
      return;
    foreach (var row in rows)
      _archive.DismissMessage(row.MailboxId, row.Header.Folder, row.Header.Id);
    foreach (var group in rows.GroupBy(row => row.MailboxId, StringComparer.OrdinalIgnoreCase)) {
      var box = MailboxById(group.Key) ?? SelectedMailbox;
      if (box is null)
        continue;
      var inbox = InboxOf(box)?.FullName ?? "";
      if (string.IsNullOrWhiteSpace(inbox)) {
        PaintSpam(group);
        continue;
      }

      await MoveRowsAsync(group.ToList(), inbox);
    }
  }

  public IReadOnlyList<SpamListItem> SpamExamples(MailPolicyScope scope) {
    var client = scope == MailPolicyScope.Client;
    return _archive.ListSpam(EmbeddingModelSpec.Id)
      .Where(row => SpamMatchesScope(row.MailboxId, client))
      .Select(row => new SpamListItem {
        MailboxId = row.MailboxId,
        Fingerprint = row.Example.Fingerprint,
        From = row.Example.From,
        Subject = row.Example.Subject,
        When = MailWhen.Line(SpamListItem.ParseDate(row.Example.DateUtc)),
        SortDate = SpamListItem.ParseDate(row.Example.DateUtc),
        Gone = row.Example.Gone
      })
      .ToList();
  }

  private bool SpamMatchesScope(string mailboxId, bool clientScope) {
    if (string.IsNullOrWhiteSpace(mailboxId))
      return true;
    var box = MailboxById(mailboxId);
    if (box is null)
      return true;
    return clientScope ? box.IsLocalStore : !box.IsLocalStore;
  }

  public void DeleteSpamExample(SpamListItem item) {
    if (item is null || string.IsNullOrWhiteSpace(item.Fingerprint))
      return;
    _archive.DismissSpam(item.MailboxId, item.Fingerprint);
  }

  public async Task NotSpamExampleAsync(SpamListItem item) {
    if (item is null || string.IsNullOrWhiteSpace(item.Fingerprint))
      return;
    var hit = _archive.LocateSpam(item.MailboxId, item.Fingerprint);
    _archive.DismissSpam(item.MailboxId, item.Fingerprint);
    if (hit is not { Found: true })
      return;
    var box = MailboxById(item.MailboxId);
    var inbox = box is null ? "" : InboxOf(box)?.FullName ?? "";
    if (string.IsNullOrWhiteSpace(inbox) || inbox.Equals(hit.Folder, StringComparison.OrdinalIgnoreCase))
      return;
    await MoveIdsAsync([hit.Uid], inbox, hit.Folder, sourceMailboxId: item.MailboxId);
  }

  [RelayCommand(CanExecute = nameof(CanOrganize))]
  private async Task MoveToFolderAsync(FolderRowViewModel? folder) {
    if (folder is null)
      return;
    await MoveRowsAsync(TargetRows(), folder.FullName);
  }

  public bool CanDropMessagesOn(FolderNodeViewModel? node, string sourceMailboxId, string fromFolder) {
    if (node?.Mailbox is null)
      return false;
    return MailDrop.CanDropMessages(
      node.Mailbox.IncomingProtocol,
      node.Mailbox.Id,
      node.Folder?.FullName,
      sourceMailboxId,
      fromFolder);
  }

  public bool CanDropFolderOn(FolderNodeViewModel? node, string sourceMailboxId, string sourceFolder) {
    if (node?.Mailbox is null || string.IsNullOrWhiteSpace(sourceFolder))
      return false;
    var row = FoldersFor(MailboxById(sourceMailboxId))
      .FirstOrDefault(f => f.FullName.Equals(sourceFolder, StringComparison.OrdinalIgnoreCase));
    var destParent = node.IsAccount || node.Folder is null ? null : node.Folder.FullName;
    return MailDrop.CanDropFolder(
      node.Mailbox.IncomingProtocol,
      node.Mailbox.Id,
      destParent,
      sourceMailboxId,
      sourceFolder,
      MailFolderRole.IsCustom(row?.Name ?? MailFolderPath.Leaf(sourceFolder), sourceFolder));
  }

  public async Task DropMessagesAsync(
    FolderNodeViewModel dest,
    string sourceMailboxId,
    string fromFolder,
    IReadOnlyList<uint> ids) {
    if (dest.Mailbox is null || ids.Count == 0)
      return;
    var destFolder = dest.Folder?.FullName ?? "";
    var idSet = ids as HashSet<uint> ?? ids.ToHashSet();
    var selected = TargetRows()
      .Where(row =>
        idSet.Contains(row.Header.Id)
        && (string.IsNullOrWhiteSpace(sourceMailboxId)
            || row.MailboxId.Equals(sourceMailboxId, StringComparison.OrdinalIgnoreCase)))
      .ToList();
    if (selected.Count > 0) {
      await MoveRowsAsync(selected, destFolder, dest.Mailbox.Id);
      return;
    }

    var matched = VisibleMessages
      .Concat(Messages)
      .Where(row =>
        idSet.Contains(row.Header.Id)
        && (string.IsNullOrWhiteSpace(sourceMailboxId)
            || row.MailboxId.Equals(sourceMailboxId, StringComparison.OrdinalIgnoreCase))
        && (string.IsNullOrWhiteSpace(fromFolder)
            || row.Header.Folder.Equals(fromFolder, StringComparison.OrdinalIgnoreCase)))
      .GroupBy(row => row.Key)
      .Select(group => group.First())
      .ToList();
    if (matched.Count > 0) {
      await MoveRowsAsync(matched, destFolder, dest.Mailbox.Id);
      return;
    }

    await MoveIdsAsync(
      ids,
      destFolder,
      fromFolder,
      destMailboxId: dest.Mailbox.Id,
      sourceMailboxId: sourceMailboxId);
  }

  public Task DropFolderAsync(
    FolderNodeViewModel dest,
    string sourceMailboxId,
    string sourceFolder) =>
    DropFoldersAsync(dest, [(sourceMailboxId, sourceFolder)]);

  public async Task DropFoldersAsync(
    FolderNodeViewModel dest,
    IReadOnlyList<(string MailboxId, string Folder)> sources) {
    if (dest.Mailbox is null)
      return;
    var roots = MailSelection.Roots(
      sources.Where(source => CanDropFolderOn(dest, source.MailboxId, source.Folder)));
    if (roots.Count == 0)
      return;
    if (roots.Count == 1) {
      await MoveDroppedFolderAsync(dest, roots[0].MailboxId, roots[0].Folder);
      return;
    }

    var moved = 0;
    foreach (var source in roots) {
      if (!CanDropFolderOn(dest, source.MailboxId, source.Folder))
        continue;
      await MoveDroppedFolderAsync(dest, source.MailboxId, source.Folder);
      moved++;
    }

    if (moved > 1)
      Status = string.Format(Copy.FoldersMoved, moved);
  }

  private async Task MoveDroppedFolderAsync(
    FolderNodeViewModel dest,
    string sourceMailboxId,
    string sourceFolder) {
    if (dest.Mailbox is null || !CanDropFolderOn(dest, sourceMailboxId, sourceFolder))
      return;
    var sourceBox = MailboxById(sourceMailboxId);
    var destBox = dest.Mailbox;
    if (sourceBox is null)
      return;
    var destParent = dest.IsAccount || dest.Folder is null ? null : dest.Folder.FullName;
    var openFolder = SelectedMailbox?.Id == sourceBox.Id ? SelectedFolder?.FullName : null;
    await RunMailMutationAsync(Copy.Moving, async token => {
      var sourceSession = await EnsureMailboxReadyAsync(sourceBox, token);
      var destSession = destBox.Id.Equals(sourceBox.Id, StringComparison.OrdinalIgnoreCase)
        ? sourceSession
        : await EnsureMailboxReadyAsync(destBox, token);
      if (sourceSession is not { IsConnected: true, SupportsFolders: true }
          || destSession is not { IsConnected: true, SupportsFolders: true }) {
        await UiAsync(() => Status = Copy.CannotMoveSystemFolder).ConfigureAwait(false);
        return;
      }

      var leaf = MailFolderPath.UniqueLeaf(
        MailFolderPath.Leaf(sourceFolder),
        SiblingNames(destBox, destParent, sourceFolder));
      if (destBox.Id.Equals(sourceBox.Id, StringComparison.OrdinalIgnoreCase)) {
        var renamed = await sourceSession.RenameFolderAsync(sourceFolder, destParent, leaf, token);
        if (!renamed.IsSuccess) {
          await UiAsync(() => Status = string.Join(" ", renamed.Messages)).ConfigureAwait(false);
          return;
        }

        await LoadFoldersAsync(sourceBox, sourceSession, token);
        var destPath = FindMovedFolder(sourceBox, destParent, leaf) ?? MailFolderPath.Combine(destParent, leaf);
        RememberMovedFolder(sourceBox.Id, sourceFolder, destPath, null);
        await SelectAfterFolderMoveAsync(sourceBox, sourceFolder, destPath, openFolder, token);
        await UiAsync(() => Status = Copy.FolderMoved).ConfigureAwait(false);
        return;
      }

      var created = await destSession.CreateFolderAsync(leaf, destParent, token);
      if (!created.IsSuccess) {
        await UiAsync(() => Status = string.Join(" ", created.Messages)).ConfigureAwait(false);
        return;
      }

      await LoadFoldersAsync(destBox, destSession, token);
      var destRoot = FindMovedFolder(destBox, destParent, leaf) ?? MailFolderPath.Combine(destParent, leaf);
      var slice = FolderSlice(sourceBox, sourceFolder);
      var failed = 0;
      var copied = 0;
      foreach (var folder in slice) {
        var destPath = MailFolderPath.Rewrite(folder.FullName, sourceFolder, destRoot) ?? destRoot;
        if (!folder.FullName.Equals(sourceFolder, StringComparison.OrdinalIgnoreCase)) {
          var nested = await destSession.CreateFolderAsync(
            MailFolderPath.Leaf(destPath),
            MailFolderPath.Parent(destPath),
            token);
          if (!nested.IsSuccess) {
            failed++;
            continue;
          }
        }

        foreach (var id in await FolderUidsAsync(sourceBox, sourceSession, folder.FullName, token)) {
          if (await CopyUidToMailboxAsync(sourceBox, sourceSession, destBox, folder.FullName, destPath, id, token))
            copied++;
          else
            failed++;
        }
      }

      if (failed > 0) {
        await LoadFoldersAsync(destBox, destSession, token);
        await UiAsync(() => Status = string.Format(Copy.MovedMessages, copied)).ConfigureAwait(false);
        return;
      }

      foreach (var folder in slice.OrderByDescending(f => f.FullName.Length)) {
        var deleted = await sourceSession.DeleteFolderAsync(folder.FullName, token);
        if (deleted.IsSuccess)
          ForgetLocalFolder(sourceBox.Id, folder.FullName);
      }

      RememberMovedFolder(sourceBox.Id, sourceFolder, destRoot, destBox.Id);
      await LoadFoldersAsync(sourceBox, sourceSession, token);
      await LoadFoldersAsync(destBox, destSession, token);
      await SelectAfterFolderMoveAsync(sourceBox, sourceFolder, destRoot, openFolder, token, destBox);
      await UiAsync(() => Status = Copy.FolderMoved).ConfigureAwait(false);
    });
  }

  [RelayCommand(CanExecute = nameof(CanOrganize))]
  private async Task MarkReadAsync() =>
    await ApplyFlagsAsync(new MailFlagUpdate { Seen = true }, row => row.Header.IsSeen = true);

  [RelayCommand(CanExecute = nameof(CanOrganize))]
  private async Task MarkUnreadAsync() =>
    await ApplyFlagsAsync(new MailFlagUpdate { Seen = false }, row => row.Header.IsSeen = false);

  [RelayCommand(CanExecute = nameof(CanOrganize))]
  private async Task ToggleFlagAsync(MessageRowViewModel? row) {
    var rows = row is null ? TargetRows() : [row];
    if (rows.Count == 0)
      return;
    var flag = !rows[0].Header.IsFlagged;
    await ApplyFlagsAsync(
      new MailFlagUpdate { Flagged = flag },
      r => r.Header.IsFlagged = flag,
      rows);
  }

  [RelayCommand(CanExecute = nameof(CanOrganize))]
  private async Task SetPriorityAsync(string? priority) {
    if (string.IsNullOrWhiteSpace(priority))
      return;
    await ApplyFlagsAsync(
      new MailFlagUpdate { Priority = priority },
      row => row.Header.Priority = priority);
  }

  [RelayCommand(CanExecute = nameof(CanOrganize))]
  private async Task DeleteMessagesAsync() {
    var rows = TargetRows();
    if (rows.Count == 0)
      return;
    if (MailMessageList.CoversAll(rows, VisibleMessages, row => row.Key))
      rows = VisibleMessages.ToList();
    foreach (var group in rows.GroupBy(row => MailMessageKey.Of(row.MailboxId, row.Header.Folder, 0))) {
      var box = MailboxById(group.Key.MailboxId) ?? SelectedMailbox;
      var folderName = group.Key.Folder;
      var groupRows = group.ToList();
      if (box is null || string.IsNullOrWhiteSpace(folderName))
        continue;
      if (!MailRetention.IsTrash(null, folderName)) {
        var trash = await EnsureTrashFolderAsync(box, CancellationToken.None);
        if (!string.IsNullOrWhiteSpace(trash)
            && !trash.Equals(folderName, StringComparison.OrdinalIgnoreCase)) {
          await MoveIdsAsync(
            TargetIds(groupRows),
            trash,
            fromFolder: folderName,
            rows: groupRows,
            sourceMailboxId: box.Id);
          continue;
        }
      }

      if (!await ApplyFlagsAsync(new MailFlagUpdate { Deleted = true }, null, groupRows))
        continue;
      DropArchived(box.Id, folderName, TargetIds(groupRows));
      RemoveRows(groupRows);
    }

    Status = "Deleted.";
  }

  [RelayCommand(CanExecute = nameof(CanCreateFolder))]
  private async Task CreateFolderAsync() {
    var node = CreateFolderTargetNode();
    var box = node?.Mailbox ?? SelectedMailbox;
    if (box is null) {
      Status = Copy.LocalArchiveOnly;
      return;
    }

    if (!MailboxFolderHostReady(box)) {
      Status = "Postclient Api is not reachable. Start the Api host for IMAP/SMTP mailboxes.";
      return;
    }

    if (box.NeedsReauth) {
      Status = Copy.MailboxNeedsReauth;
      return;
    }

    if (!ShowNewFolderFor(node, box)) {
      Status = Copy.CannotCreateFolderHere;
      return;
    }

    var name = await PromptAsync(Copy.NewFolder, Copy.FolderName, confirmOnly: false, Copy.FolderName);
    if (string.IsNullOrWhiteSpace(name))
      return;
    var selected = node?.IsAccount == true ? null : node?.Folder ?? SelectedFolder;
    var nested = NestedFoldersAllowed(box);
    // Account root (and one-level hosts): create under mailbox root. Nested hosts: under nestable folders.
    var parent = MailFolderNesting.CreateParent(
      node?.IsAccount == true,
      nested,
      selected?.Name,
      selected?.FullName,
      selected?.CanCreateChildren ?? true);
    var leaf = name.Trim();
    await RunMailMutationAsync(Copy.CreatingFolder, async token => {
      var session = await EnsureMailboxReadyAsync(box, token);
      if (session is not { IsConnected: true, SupportsFolders: true }) {
        await UiAsync(() => Status = box.IsLocalStore
          ? ""
          : "Postclient Api is not reachable. Start the Api host for IMAP/SMTP mailboxes.")
          .ConfigureAwait(false);
        return;
      }

      var result = await session.CreateFolderAsync(leaf, parent, token);
      if (!result.IsSuccess) {
        await UiAsync(() => {
          Status = string.Join(" ", result.Messages);
          NoteMailboxAuthFailure(box, result.Messages);
        }).ConfigureAwait(false);
        return;
      }

      await LoadFoldersAsync(box, session, token);
      await UiAsync(() => {
        EnsureFolderRow(box, parent, leaf);
        Status = Copy.FolderCreated;
      }).ConfigureAwait(false);
    });
  }

  private void EnsureFolderRow(MailboxAccount box, string? parent, string leaf) {
    var hinted = FoldersFor(box).FirstOrDefault()?.Delimiter ?? '\0';
    var full = MailFolderPath.Combine(parent, leaf, hinted);
    if (string.IsNullOrWhiteSpace(full))
      return;
    if (!_foldersByMailbox.TryGetValue(box.Id, out var rows)) {
      rows = [];
      _foldersByMailbox[box.Id] = rows;
    }

    if (rows.Any(folder => folder.FullName.Equals(full, StringComparison.OrdinalIgnoreCase)))
      return;
    rows.Add(new FolderRowViewModel {
      FullName = full,
      Name = MailFolderRole.DisplayName(leaf, full),
      Delimiter = MailFolderPath.Separator(full, hinted),
      CanCreateChildren = NestedFoldersAllowed(box)
    });
    RebuildFolderTree();
    if (SelectedMailbox?.Id == box.Id)
      SyncFoldersCollection(box);
  }

  [RelayCommand(CanExecute = nameof(CanEmptyFolder))]
  private async Task EmptyFolderAsync() {
    var node = TargetFolderNodes().FirstOrDefault();
    var folder = node?.Folder ?? SelectedFolder;
    var box = node?.Mailbox ?? SelectedMailbox;
    if (folder is null
        || box is null
        || !MailFolderRole.CanEmpty(folder.Name, folder.FullName, box.IncomingProtocol))
      return;
    var purge = MailRetention.IsTrash(folder.Name, folder.FullName);
    var confirm = string.Format(purge ? Copy.EmptyTrashConfirm : Copy.EmptyFolderConfirm, folder.Name);
    if (!await ConfirmAsync(purge ? Copy.DeleteAllItems : Copy.EmptyFolder, confirm))
      return;
    await RunMailMutationAsync(Copy.EmptyingFolder, async token => {
      NoteUiMailChange();
      var session = await EnsureMailboxReadyAsync(box, token);
      if (session is not { IsConnected: true, SupportsFolders: true }) {
        await UiAsync(() => Status = box.IsLocalStore
          ? ""
          : "Postclient Api is not reachable. Start the Api host for IMAP/SMTP mailboxes.")
          .ConfigureAwait(false);
        return;
      }

      var trash = purge ? null : await EnsureTrashFolderAsync(box, token);
      var result = await session.EmptyFolderAsync(folder.FullName, trash, token);
      if (!result.IsSuccess) {
        await UiAsync(() => Status = string.Join(" ", result.Messages)).ConfigureAwait(false);
        return;
      }

      ForgetLocalFolder(box.Id, folder.FullName);
      await UiAsync(() => {
        folder.Total = 0;
        folder.Unread = 0;
        if (SelectedMailbox?.Id.Equals(box.Id, StringComparison.OrdinalIgnoreCase) == true
            && SelectedFolder?.FullName.Equals(folder.FullName, StringComparison.OrdinalIgnoreCase) == true) {
          Messages.Clear();
          VisibleMessages.Clear();
          SelectedMessages.Clear();
          _selectedKeys.Clear();
          SelectedMessage = null;
          ClearReading();
          RefreshFolderStats();
          ReloadOpenFolderViaWorkspace();
        }

        NotifyFolderCounts();
        Status = Copy.FolderEmptied;
      }).ConfigureAwait(false);
    });
  }

  [RelayCommand(CanExecute = nameof(CanEmptyFolder))]
  private async Task MarkFolderReadAsync() =>
    await MarkFolderSeenAsync(true);

  [RelayCommand(CanExecute = nameof(CanEmptyFolder))]
  private async Task MarkFolderUnreadAsync() =>
    await MarkFolderSeenAsync(false);

  [RelayCommand(CanExecute = nameof(CanDeleteCustomFolder))]
  private async Task DeleteCustomFolderAsync() {
    var targets = TargetCustomFolderRoots();
    if (targets.Count == 0)
      return;
    if (targets.Any(target => !MailFolderRole.IsCustom(target.Folder.Name, target.Folder.FullName))) {
      Status = Copy.CannotDeleteSystemFolder;
      return;
    }

    var confirm = targets.Count == 1
      ? string.Format(Copy.DeleteFolderConfirm, targets[0].Folder.Name)
      : string.Format(Copy.DeleteFoldersConfirm, targets.Count);
    if (!await ConfirmAsync(Copy.DeleteFolder, confirm))
      return;
    var open = SelectedMailbox is { } openBox
      && SelectedFolder is { } current
      && targets.Any(target =>
        target.Box.Id.Equals(openBox.Id, StringComparison.OrdinalIgnoreCase)
        && MailFolderPath.IsSelfOrUnder(current.FullName, target.Folder.FullName));
    await RunMailMutationAsync(Copy.DeletingFolder, async token => {
      var deleted = 0;
      foreach (var group in targets.GroupBy(target => target.Box.Id, StringComparer.OrdinalIgnoreCase)) {
        var box = group.First().Box;
        var session = await EnsureMailboxReadyAsync(box, token);
        if (session is not { IsConnected: true, SupportsFolders: true }) {
          await UiAsync(() => Status = Copy.CannotDeleteSystemFolder).ConfigureAwait(false);
          return;
        }

        foreach (var target in group.OrderByDescending(item => item.Folder.FullName.Length)) {
          foreach (var folder in FolderSlice(box, target.Folder.FullName)
            .OrderByDescending(item => item.FullName.Length)) {
            var result = await session.DeleteFolderAsync(folder.FullName, token);
            if (!result.IsSuccess) {
              await UiAsync(() => Status = string.Join(" ", result.Messages)).ConfigureAwait(false);
              return;
            }

            ForgetLocalFolder(box.Id, folder.FullName);
          }

          deleted++;
        }

        await LoadFoldersAsync(box, session, token);
      }

      var status = deleted <= 1 ? Copy.FolderDeleted : string.Format(Copy.FoldersDeleted, deleted);
      await UiAsync(() => {
        if (open) {
          ClearOpenFolderSession();
          Messages.Clear();
          VisibleMessages.Clear();
          SelectedMessage = null;
          ClearReading();
        }

        Status = status;
      }).ConfigureAwait(false);
    });
  }

  private async Task MarkFolderSeenAsync(bool seen) {
    var session = ActiveSession;
    var box = SelectedMailbox;
    var folder = SelectedFolder;
    if (box is null || folder is null)
      return;
    NoteUiMailChange();
    var previous = Messages.Select(row => (row, row.Header.IsSeen, row.Header.IsFlagged)).ToList();
    foreach (var row in Messages) {
      row.Header.IsSeen = seen;
      row.RefreshMarks();
    }

    folder.Unread = seen ? 0 : folder.Total;
    var pending = UsesImap(box);
    if (Messages.Count > 0)
      _archive.SetLocalFlags(
        box.Id,
        folder.FullName,
        Messages.Select(row => (row.Header.Id, seen, row.Header.IsFlagged)),
        pending);
    else
      _archive.SetSeen(box.Id, folder.FullName, seen);
    NotifyFolderCounts();
    RefreshFolderStats();
    Status = seen ? Copy.FolderMarkedRead : Copy.FolderMarkedUnread;
    if (session is not { IsConnected: true, SupportsFolders: true })
      return;
    Result result;
    try {
      result = await session.SetFolderSeenAsync(folder.FullName, seen, CancellationToken.None);
    }
    catch (OperationCanceledException) {
      return;
    }

    if (result.IsSuccess) {
      _archive.ClearPendingFlags(box.Id, folder.FullName, Messages.Select(row => row.Header.Id));
      return;
    }

    if (IsSoftFlagFailure(result))
      return;
    foreach (var item in previous) {
      item.row.Header.IsSeen = item.IsSeen;
      item.row.RefreshMarks();
    }

    _archive.SetLocalFlags(
      box.Id,
      folder.FullName,
      previous.Select(item => (item.row.Header.Id, item.IsSeen, item.IsFlagged)),
      pending: false);
    ApplyOpenedFolderCounts();
    NotifyFolderCounts();
    RefreshFolderStats();
    Status = string.Join(" ", result.Messages);
  }

  private async Task<bool> ConfirmAsync(string title, string message) {
    var result = await PromptAsync(title, message, confirmOnly: true);
    return result is not null;
  }

  private async Task<string?> PromptAsync(string title, string message, bool confirmOnly, string? placeholder = null) {
    if (PromptRequested is null)
      return confirmOnly ? "" : null;
    return await PromptRequested(new PromptRequest {
      Title = title,
      Message = message,
      ConfirmOnly = confirmOnly,
      Placeholder = placeholder ?? ""
    });
  }

  private void ForgetLocalFolder(string mailboxId, string folder) =>
    DropArchived(mailboxId, folder);

  private void DropArchived(
    string mailboxId,
    string folder,
    IReadOnlyCollection<uint>? uids = null) {
    DeleteEmlFiles(
      uids is null
        ? _archive.RemoveFolder(mailboxId, folder)
        : _archive.RemoveUids(mailboxId, folder, uids));
    if (IsInitialSyncComplete(mailboxId))
      _semantic.Wake();
  }

  private static void DeleteEmlFiles(IEnumerable<string> paths) {
    foreach (var path in paths) {
      try {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
          File.Delete(path);
      }
      catch {
      }
    }
  }

  private string ReplySubject() {
    if (SelectedMessage is null)
      return "";
    return SelectedMessage.Header.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase)
      ? SelectedMessage.Header.Subject
      : "Re: " + SelectedMessage.Header.Subject;
  }

  private string QuotedBody() =>
    string.IsNullOrWhiteSpace(ReadingBody) ? "" : "\n\n--- Original message ---\n" + ReadingBody;

  private void OpenCompose(
    string title,
    IReadOnlyList<MailRecipient>? to,
    IReadOnlyList<MailRecipient>? cc,
    string subject,
    string body) {
    if (!TryComposeIdentities(out var identities, out var selected) || selected is null) {
      Status = "Add a mailbox to send From.";
      return;
    }

    var compose = new ComposeViewModel(identities, selected, title, EnsureComposeSessionAsync);
    if (to is { Count: > 0 })
      compose.ToField.AddFromText(JoinRecipients(to));
    if (cc is { Count: > 0 })
      compose.CcField.AddFromText(JoinRecipients(cc));
    compose.Subject = subject;
    compose.Body = body;
    if (_reading is not null && title.StartsWith("Reply", StringComparison.OrdinalIgnoreCase)) {
      compose.InReplyTo = _reading.Header.MessageId;
      compose.References = MailId.ThreadLine(_reading.Header.InReplyTo, _reading.Header.MessageId);
    }

    compose.Sent += RememberSent;
    ComposeRequested?.Invoke(compose);
  }

  private bool TryComposeIdentities(out List<ComposeIdentity> identities, out ComposeIdentity? selected) {
    identities = [];
    selected = null;
    foreach (var box in Mailboxes) {
      var row = new ComposeIdentity { Account = box, Session = SessionFor(box) };
      identities.Add(row);
      if (SelectedMailbox is not null && box.Id == SelectedMailbox.Id)
        selected = row;
    }

    selected ??= identities.FirstOrDefault();
    return identities.Count > 0;
  }

  private async Task<IMailSession?> EnsureComposeSessionAsync(ComposeIdentity identity, CancellationToken token) {
    var box = identity.Account;
    if (SessionFor(box) is { IsConnected: true } live)
      return live;
    var password = PasswordFor(box);
    var oauth = MailAuthKind.IsOAuth(box.AuthKind);
    if (string.IsNullOrWhiteSpace(password) && !oauth)
      return null;
    var ok = await ConnectMailboxCoreAsync(box, password, token);
    return ok ? SessionFor(box) : null;
  }

  private void RememberSent(MailSendRequest request, string messageId, string mailboxId) {
    var box = _files.Current.FindMailbox(mailboxId) ?? SelectedMailbox;
    if (box is null)
      return;
    if (TracksCertifiedReceipts(box)) {
      _receipts.Remember(new SentDispatch {
        MailboxId = box.Id,
        MessageId = messageId,
        Subject = request.Subject ?? "",
        To = request.To.Select(r => r.Address).ToList(),
        SentAt = DateTimeOffset.UtcNow,
        Status = ReceiptStatus.Submitted
      });
      Status = string.Format(Copy.SentFromCertified, box.Label);
    }
    else
      Status = string.Format(Copy.SentFrom, box.Label);

    // Host files Sent into the archive during /api/mailboxes/{id}/send; refresh UI + wake sync.
    _ = RefreshAfterSendAsync(box);
  }

  private async Task RefreshAfterSendAsync(MailboxAccount box) {
    try {
      var api = ApiClient();
      if (api is not null)
        _ = await api.WakeSyncAsync().ConfigureAwait(true);
      // Host SendAsync files Sent before returning; give the archive a moment then refresh.
      await Task.Delay(400).ConfigureAwait(true);
      var sentFolder = FoldersFor(box)
        .FirstOrDefault(folder => MailFolderRole.Kind(folder.Name, folder.FullName) == "sent");
      if (sentFolder is null)
        return;
      var counts = _archive.FolderCounts(box.Id, sentFolder.FullName);
      await UiAsync(() => RefreshIndexedFolderCounts(box.Id, sentFolder.FullName, counts))
        .ConfigureAwait(true);
      if (SelectedMailbox?.Id.Equals(box.Id, StringComparison.OrdinalIgnoreCase) == true
          && SelectedFolder?.FullName.Equals(sentFolder.FullName, StringComparison.OrdinalIgnoreCase) == true)
        await UiAsync(ReloadOpenFolderViaWorkspace).ConfigureAwait(true);
    }
    catch {
    }
  }

  private static bool TracksCertifiedReceipts(MailboxAccount? box) =>
    box is not null && box.TracksCertifiedReceipts;

  private bool TracksCertifiedReceipts(string mailboxId) {
    var box = _files.Current.FindMailbox(mailboxId)
      ?? Mailboxes.FirstOrDefault(m => m.Id.Equals(mailboxId, StringComparison.OrdinalIgnoreCase));
    return TracksCertifiedReceipts(box);
  }

  private void DropOrdinaryReceiptWaits() {
    foreach (var box in Mailboxes) {
      if (!TracksCertifiedReceipts(box))
        _receipts.ForgetMailbox(box.Id);
    }
  }

  private bool CanConnect() =>
    !IsBusy && SelectedMailbox is not null;

  private bool CanGetMessages() =>
    !IsBusy && SelectedMailbox is not null && !SelectedMailbox.IsLocalStore;

  private string PassStatusLine(Result<SyncPassResponse> pass, string ran) {
    if (!pass.IsSuccess)
      return string.Join(" ", pass.Messages);
    if (pass.Value?.AlreadyRunning == true)
      return Copy.SyncAlreadyRunning;
    return ran;
  }

  /// <summary>Import EML/Thunderbird only into local stores — remote mail is synced by the Api.</summary>
  private bool CanImportIntoLocalStore() =>
    !IsBusy && SelectedMailbox is { IsLocalStore: true };

  private bool CanMoveSelectedStore() =>
    !IsBusy
    && (SelectedFolderNode?.Mailbox ?? SelectedMailbox) is { IsLocalStore: true, StorePath: not null and not "" };

  private bool CanExportLocalArchive() =>
    !IsBusy && (SelectedFolderNode?.Mailbox ?? SelectedMailbox) is { IsLocalStore: true };

  private bool CanStartCompose() =>
    SelectedMailbox is { IsLocalStore: false } && ActiveSession is { IsConnected: true };

  private bool CanReply() =>
    !IsBusy && SelectedMessage is not null
    && (ActiveSession is { IsConnected: true } || SelectedMailbox is { IsLocalStore: true });

  private bool HasMessageSelection() =>
    SelectedMessages.Count > 0 || SelectedMessage is not null;

  private bool CanSessionFolders() =>
    !IsBusy && ActiveSession is { IsConnected: true, SupportsFolders: true };

  private bool CanOrganize() =>
    !IsBusy && HasMessageSelection() && SelectedMailbox is not null
    && (ActiveSession is { IsConnected: true, SupportsFolders: true } || SelectedMailbox.IsLocalStore);

  private bool CanManageFolders() =>
    CanSessionFolders() && SelectedMailbox is not null;

  private bool CanCreateFolder() {
    if (IsBusy)
      return false;
    var node = CreateFolderTargetNode();
    var box = node?.Mailbox ?? SelectedMailbox;
    if (box is null || !MailboxFolderHostReady(box))
      return false;
    return ShowNewFolderFor(node, box);
  }

  private bool MailboxFolderHostReady(MailboxAccount box) =>
    box.IsLocalStore
    || ApiClient() is not null
    || SessionFor(box) is { IsConnected: true };

  private FolderNodeViewModel? CreateFolderTargetNode() {
    // Account roots are valid create targets; TargetFolderNodes() excludes them on purpose
    // (empty/delete/mark apply to folders only).
    if (SelectedFolderNode is { IsAllEmails: false } primary)
      return primary;
    return SelectedFolderNodes.FirstOrDefault(node => node is { IsAllEmails: false });
  }

  private bool NestedFoldersAllowed(MailboxAccount box) {
    var rows = FoldersFor(box);
    return MailFolderNesting.MailboxAllowsNested(
      MailFolderLayout.For(box),
      rows.Select(folder => (folder.FullName, folder.Delimiter, folder.CanCreateChildren)));
  }

  private bool ShowNewFolderFor(FolderNodeViewModel? node, MailboxAccount? box) {
    if (node is null || box is null)
      return false;
    var folder = node.IsAccount ? null : node.Folder;
    return MailFolderNesting.ShowNewFolder(
      node.IsAccount,
      node.IsAllEmails,
      NestedFoldersAllowed(box),
      folder?.Name,
      folder?.FullName,
      folder?.CanCreateChildren ?? true);
  }

  private bool CanEmptyFolder() {
    var node = TargetFolderNodes().FirstOrDefault();
    var folder = node?.Folder ?? SelectedFolder;
    var box = node?.Mailbox ?? SelectedMailbox;
    if (folder is null || box is null)
      return false;
    return MailFolderRole.CanEmpty(folder.Name, folder.FullName, box.IncomingProtocol);
  }

  private bool CanDeleteCustomFolder() =>
    !IsBusy && TargetCustomFolderRoots().Count > 0;

  partial void OnEditorIncomingProtocolChanged(ChoiceRow value) {
    ApplyIncomingPortDefault();
    if (!_applyingProvider && MailProvider.HasHostPreset(EditorProvider.Id))
      ApplyProviderPreset();
  }

  partial void OnEditorIncomingSecurityChanged(ChoiceRow value) =>
    ApplyIncomingPortDefault();

  partial void OnEditorSmtpSecurityChanged(ChoiceRow value) {
    if (MailSecurity.IsDefaultSmtpPort((int)EditorSmtpPort))
      EditorSmtpPort = MailSecurity.DefaultSmtpPort(value.Id);
  }

  private void ApplyIncomingPortDefault() {
    if (MailSecurity.IsDefaultIncomingPort((int)EditorIncomingPort))
      EditorIncomingPort = MailSecurity.DefaultIncomingPort(EditorIncomingProtocol.Id, EditorIncomingSecurity.Id);
  }

  partial void OnEditorProviderChanged(ChoiceRow value) {
    if (_applyingProvider)
      return;
    ApplyProviderPreset();
    UpdateAuthUi();
  }

  partial void OnEditorCertifiedKindChanged(ChoiceRow value) {
    if (_applyingProvider)
      return;
    UpdateAuthUi();
  }

  public void ApplyListSort(string header, bool descending) {
    _listSortHeader = string.IsNullOrWhiteSpace(header) ? "Date" : header;
    _listSortDescending = descending;
    RebuildVisible();
  }

  partial void OnUnwrapEnvelopeChanged(bool value) {
    var configuration = _files.Current;
    configuration.UnwrapEnvelope = value;
    _files.Save(configuration);
    if (_reading is not null)
      ApplyReading(_reading);
  }

  partial void OnGroupConversationsChanged(bool value) {
    var configuration = _files.Current;
    configuration.GroupConversations = value;
    _files.Save(configuration);
    RebuildVisible();
  }

  partial void OnBlockRemoteContentChanged(bool value) {
    var configuration = _files.Current;
    configuration.BlockRemoteContent = value;
    _files.Save(configuration);
    _allowRemoteForMessage = false;
    if (_reading is not null)
      ApplyReading(_reading, keepKind: true);
    NotifyRemoteContent();
  }

  public bool ShowRemoteContentBanner =>
    HasReading
    && ShowHtmlBody
    && BlockRemoteContent
    && !_allowRemoteForMessage
    && _readingHasRemoteContent;

  [RelayCommand(CanExecute = nameof(CanShowRemoteImages))]
  private void ShowRemoteImages() {
    if (!CanShowRemoteImages())
      return;
    _allowRemoteForMessage = true;
    if (_reading is not null)
      ApplyReading(_reading, keepKind: true);
    NotifyRemoteContent();
  }

  private bool CanShowRemoteImages() =>
    ShowRemoteContentBanner;

  partial void OnReadingBodyKindChanged(string value) {
    if (_syncingBodyKind)
      return;
    var kind = MailBodyKind.Normalize(value);
    if (!MailBodyKind.IsSource(kind)) {
      _bodyPreference = MailBodyKind.Preference(kind);
      var configuration = _files.Current;
      configuration.ReadingBodyKind = _bodyPreference;
      _files.Save(configuration);
    }

    NotifyBodyKind();
    if (_reading is not null)
      ApplyReading(_reading, keepKind: true);
  }

  [RelayCommand]
  private void SetReadingKind(string? kind) {
    var next = MailBodyKind.Normalize(kind);
    if (MailBodyKind.IsFattura(next) && !UseFatturaPa)
      next = MailBodyKind.Html;
    ReadingBodyKind = next;
  }

  [RelayCommand]
  private void ViewFatturaPa() {
    if (UseFatturaPa)
      SetReadingKind(MailBodyKind.Fattura);
  }

  [RelayCommand]
  private void SetReadingLayout(string? layout) {
    ReadingLayout = MailLayout.Normalize(layout);
  }

  private void ApplyBodyKind(string kind) {
    _syncingBodyKind = true;
    ReadingBodyKind = kind;
    _syncingBodyKind = false;
    NotifyBodyKind();
  }

  partial void OnReadingLayoutChanged(string value) {
    var layout = MailLayout.Normalize(value);
    if (layout != value) {
      ReadingLayout = layout;
      return;
    }

    var configuration = _files.Current;
    configuration.ReadingLayout = layout;
    _files.Save(configuration);
    OnPropertyChanged(nameof(IsWideLayout));
    OnPropertyChanged(nameof(IsStackedLayout));
    OnPropertyChanged(nameof(LayoutToggleLabel));
  }

  partial void OnHasReadingChanged(bool value) =>
    NotifyBodyKind();

  private void NotifyRemoteContent() {
    OnPropertyChanged(nameof(ShowRemoteContentBanner));
    ShowRemoteImagesCommand.NotifyCanExecuteChanged();
  }

  private void NotifyBodyKind() {
    OnPropertyChanged(nameof(ShowHtmlBody));
    OnPropertyChanged(nameof(ShowTextBody));
    OnPropertyChanged(nameof(ShowSourceBody));
    OnPropertyChanged(nameof(ShowFatturaBody));
    OnPropertyChanged(nameof(IsHtmlKind));
    OnPropertyChanged(nameof(IsTextKind));
    OnPropertyChanged(nameof(IsSourceKind));
    OnPropertyChanged(nameof(IsFatturaKind));
    OnPropertyChanged(nameof(HtmlEngineReady));
    NotifyRemoteContent();
    OnPropertyChanged(nameof(ShowFatturaPaTools));
  }

  public void NotifyFeatures() {
    FeatureGate.Use(_files.Current.Features);
    OnPropertyChanged(nameof(Providers));
    OnPropertyChanged(nameof(UseFascicolo));
    OnPropertyChanged(nameof(UseFatturaPa));
    OnPropertyChanged(nameof(UseEnvelopeTools));
    OnPropertyChanged(nameof(UseDeliveryColumn));
    OnPropertyChanged(nameof(UseTypeColumn));
    OnPropertyChanged(nameof(ShowFatturaPaTools));
    NotifyBodyKind();
    if (MailBodyKind.IsFattura(ReadingBodyKind) && !UseFatturaPa)
      SetReadingKind(MailBodyKind.Html);
  }

  partial void OnHasReadingFatturaChanged(bool value) =>
    OnPropertyChanged(nameof(ShowFatturaPaTools));

  public void DisableHtmlEngine(string? reason = null) {
    if (!HtmlEngineReady)
      return;
    HtmlEngineReady = false;
    NotifyBodyKind();
    Status = string.IsNullOrWhiteSpace(reason) ? WebViewSetup.MissingEngineHint() : reason;
  }

  partial void OnMessageFilterChanged(string value) {
    if (string.IsNullOrWhiteSpace(value))
      RebuildVisible();
    else
      ScheduleSearch(immediate: false);
  }

  [RelayCommand]
  private void ClearMessageFilter() =>
    MessageFilter = "";

  private bool CanSignIn() =>
    !IsBusy;

  partial void OnSelectedMailboxChanged(MailboxAccount? value) {
    ConnectCommand.NotifyCanExecuteChanged();
    GetMessagesCommand.NotifyCanExecuteChanged();
    NotifyLocalArchiveCommands();
    NotifyMessageCommands();
    if (value is null)
      return;
    SyncFoldersCollection(value);
    if (SessionFor(value) is { IsConnected: true })
      return;
    if (!_uiReady)
      return;
    if (!AccountSettingsOpen)
      _ = ConnectAsync();
  }

  partial void OnSelectedFolderNodeChanged(FolderNodeViewModel? value) {
    if (_syncingTree || value is null)
      return;
    if (value.IsAllEmails) {
      if (value.Folder is { } all)
        SelectedFolder = all;
      OnPropertyChanged(nameof(ShowFolderContext));
      OnPropertyChanged(nameof(ShowNewFolder));
      OnPropertyChanged(nameof(ShowDetachPst));
      DetachPstCommand.NotifyCanExecuteChanged();
      return;
    }

    if (value.Mailbox is { } box && SelectedMailbox?.Id != box.Id)
      SelectedMailbox = box;
    if (value.Folder is { } folder)
      SelectedFolder = folder;
    else if (value.IsAccount && value.Mailbox is { } account)
      SelectedFolder = InboxOf(account);
    OnPropertyChanged(nameof(ShowFolderContext));
    OnPropertyChanged(nameof(ShowDetachPst));
    NotifyFolderCommands();
  }

  public bool ShowFolderContext =>
    SelectedFolderNode is not { IsAllEmails: true }
    && TargetFolderNodes().Count > 0;

  public bool ShowNewFolder =>
    CanCreateFolder();

  public bool ShowDetachPst =>
    !IsBusy
    && SelectedFolderNode is { IsAccount: true, Mailbox: { } box }
    && box.IsLocalStore;

  partial void OnIsBusyChanged(bool value) {
    OnPropertyChanged(nameof(ShowDetachPst));
    DetachPstCommand.NotifyCanExecuteChanged();
    CreateClientBundleCommand.NotifyCanExecuteChanged();
    CreateServerBundleCommand.NotifyCanExecuteChanged();
    OpenBundleCommand.NotifyCanExecuteChanged();
    NotifyLocalArchiveCommands();
    NotifyFolderCommands();
  }

  partial void OnSelectedFolderChanged(FolderRowViewModel? value) {
    RefreshFolderStats();
    NotifyFolderCommands();
    if (value is null || _syncingTree || _suppressFolderLoad)
      return;
    if (IsAllEmailsFolder(value)) {
      if (SelectedMessage is not null) {
        SelectedMessages.Clear();
        _selectedKeys.Clear();
        SelectedMessage = null;
      }

      ClearReading();
      KickAllEmailsLoad();
      return;
    }

    if (MailFolderRole.IsNamespace(value.Name, value.FullName)) {
      ClearOpenFolderSession();
      CancelAndDrop(ref _folderLoad);
      Messages.Clear();
      VisibleMessages.Clear();
      SelectedMessages.Clear();
      _selectedKeys.Clear();
      SelectedMessage = null;
      ClearReading();
      Status = "";
      return;
    }

    if (SelectedMessage is not null
        && !SelectedMessage.Header.Folder.Equals(value.FullName, StringComparison.OrdinalIgnoreCase)) {
      SelectedMessages.Clear();
      _selectedKeys.Clear();
      SelectedMessage = null;
    }

    if (_reading is not null
        && !_reading.Header.Folder.Equals(value.FullName, StringComparison.OrdinalIgnoreCase))
      ClearReading();
    KickFolderLoad(value.FullName);
  }

  partial void OnSelectedMessageChanged(MessageRowViewModel? value) {
    NotifyMessageCommands();
    if (value is null) {
      if (!_syncingList && SelectedMessages.Count == 0)
        _selectedKeys.Clear();
      return;
    }

    _selectedKeys.Add(value.Key);
    if (IsLoadedBody(value.Header))
      return;
    _ = OpenMessageAsync(value);
  }

  private async Task OpenMessageAsync(MessageRowViewModel row) {
    if (_screenshotSample)
      return;
    _readingLoad?.Cancel();
    _readingLoad?.Dispose();
    var cts = new CancellationTokenSource();
    _readingLoad = cts;
    try {
      await LoadBodyAsync(row.Header, cts.Token, row.MailboxId);
    }
    catch (OperationCanceledException) {
    }
  }

  private void FillEditor(MailboxAccount box) {
    _pendingOauth = null;
    EditorName = box.SenderName.Length > 0 ? box.SenderName : box.DisplayName;
    EditorAddress = box.Address;
    EditorShareAccount = true;
    EditorUsername = box.Username;
    EditorPassword = "";
    EditorGoogleClientId = _files.Current.GoogleClientId;
    EditorGoogleClientSecret = StoredGoogleClientSecret();
    EditorMicrosoftClientId = _files.Current.MicrosoftClientId;
    _applyingProvider = true;
    EditorIncomingProtocol = ChoiceRow.Incoming(box.IncomingProtocol);
    EditorIncomingSecurity = ChoiceRow.Security(box.IncomingSecurity, box.ImapSsl);
    EditorIncomingHost = box.ImapHost;
    EditorStorePath = box.DataFile;
    EditorIncomingPort = box.ImapPort;
    EditorSmtpSecurity = ChoiceRow.Security(box.SmtpSecurity, box.SmtpSsl);
    EditorSmtpHost = box.SmtpHost;
    EditorSmtpPort = box.SmtpPort;
    EditorProvider = ChoiceRow.Provider(box.IsLocalStore ? MailProvider.Store : box.Provider);
    EditorCertifiedKind = ChoiceRow.Certified(
      MailCertifiedKind.ForProvider(box.Provider, box.CertifiedKind));
    RebuildArchiveStoreChoices();
    EditorArchiveStore = ArchiveStoreChoices.FirstOrDefault(c =>
      c.Id.Equals(box.ArchiveStoreId, StringComparison.OrdinalIgnoreCase))
      ?? ArchiveStoreChoices[0];
    _applyingProvider = false;
    UpdateAuthUi();
  }

  private async Task SignInProviderAsync(string kind) {
    IsBusy = true;
    SignInGoogleCommand.NotifyCanExecuteChanged();
    SignInMicrosoftCommand.NotifyCanExecuteChanged();
    Status = "Waiting for sign-in…";
    IdentityHubSignInRequested?.Invoke(kind);
    await Task.CompletedTask;
  }

  public async Task CompleteIdentityHubSignIn(string kind, string json) {
    IsBusy = false;
    SignInGoogleCommand.NotifyCanExecuteChanged();
    SignInMicrosoftCommand.NotifyCanExecuteChanged();
    _pendingHubJson = json;
    _pendingHubKind = kind;
    // Parse Hub session only - do not fetch/renew mailbox tokens on the client.
    var result = _auth.CompleteHubSignIn(json, kind);
    await CompleteSignInAsync(kind, result).ConfigureAwait(true);
  }

  /// <summary>
  /// Hands the Hub desktop session to the Api host. Client login only enrols;
  /// the host persists Hub refresh and renews mailbox tokens.
  /// </summary>
  private async Task PushHubEnrolmentAsync(string mailboxId, string? authKind, string? json) {
    if (string.IsNullOrWhiteSpace(mailboxId) || string.IsNullOrWhiteSpace(json))
      return;
    try {
      using var api = PostClientApiClient.TryCreateFromConnectionFile();
      if (api is null) {
        Status = "Postclient Api is not reachable. Start the Api host to keep Hub sign-in.";
        return;
      }

      var pushed = await api.CompleteHubAsync(mailboxId, authKind ?? "", json).ConfigureAwait(false);
      if (!pushed.IsSuccess) {
        var detail = string.Join(" ", pushed.Messages);
        AppLog.Write("Api Hub enrolment: " + detail);
        Status = "Could not register Hub session with Api: " + detail;
        return;
      }

      var box = MailboxById(mailboxId);
      if (box is not null) {
        box.NeedsReauth = false;
        _files.Save(_files.Current);
        var node = FolderTree.FirstOrDefault(n => n.Mailbox?.Id == box.Id);
        node?.NotifyCounts();
      }

      // Drop any leftover user-profile Hub tokens so startup migration cannot clobber the host.
      if (_secrets is LayeredSecretStore layered)
        layered.DiscardUserOauth(mailboxId);
    }
    catch (Exception ex) {
      AppLog.Write(ex);
      Status = "Could not register Hub session with Api: " + ex.Message;
    }
  }

  public void CancelIdentityHubSignIn(string? message) {
    IsBusy = false;
    SignInGoogleCommand.NotifyCanExecuteChanged();
    SignInMicrosoftCommand.NotifyCanExecuteChanged();
    if (!string.IsNullOrWhiteSpace(message))
      Status = message;
  }

  public string HubLoginUrl(string kind) =>
    _auth.DesktopLoginUrl(kind);

  private async Task CompleteSignInAsync(string kind, Result<OAuthTokenSet> result) {
    if (!result.IsSuccess || result.Value is null) {
      var text = string.Join(" ", result.Messages);
      Status = string.IsNullOrWhiteSpace(text) ? "Sign-in failed." : text;
      OauthHint = Status;
      return;
    }

    var hubJson = _pendingHubJson;
    var hubKind = _pendingHubKind ?? kind;
    _pendingOauth = result.Value;
    if (!string.IsNullOrWhiteSpace(result.Value.Email)) {
      EditorAddress = result.Value.Email;
      EditorUsername = result.Value.Email;
    }

    if (string.IsNullOrWhiteSpace(EditorName))
      EditorName = EditorAddress;
    _applyingProvider = true;
    EditorProvider = ChoiceRow.Provider(
      kind == MailAuthKind.Microsoft ? MailProvider.Outlook : MailProvider.Gmail);
    _applyingProvider = false;
    ApplyProviderPreset();
    UpdateAuthUi();
    if (string.IsNullOrWhiteSpace(EditorAddress) || string.IsNullOrWhiteSpace(EditorIncomingHost)) {
      Status = "Signed in as "
        + (string.IsNullOrWhiteSpace(result.Value.Email) ? "the account" : result.Value.Email)
        + ". Fill Address and incoming host, then Save Account.";
      return;
    }

    WriteMailbox(closeSettings: false, pushHub: false);
    var box = SelectedMailbox;
    if (box is not null && !string.IsNullOrWhiteSpace(hubJson)) {
      Status = "Signed in as "
        + (string.IsNullOrWhiteSpace(result.Value.Email) ? "the account" : result.Value.Email)
        + ". Registering with Postclient Api…";
      await PushHubEnrolmentAsync(box.Id, hubKind, hubJson).ConfigureAwait(true);
    }

    Status = "Signed in as "
      + (string.IsNullOrWhiteSpace(result.Value.Email) ? "the account" : result.Value.Email)
      + ". Connecting…";
    await ConnectAsync().ConfigureAwait(true);
  }

  private MailboxAccount MailboxToSave() {
    var byAddress = _files.Current.FindMailboxByAddress(EditorAddress);
    if (byAddress is not null)
      return byAddress;
    if (SelectedMailbox is null)
      return new MailboxAccount();
    if (_pendingOauth is not null
        && !string.IsNullOrWhiteSpace(SelectedMailbox.Address)
        && !SelectedMailbox.Address.Equals(EditorAddress.Trim(), StringComparison.OrdinalIgnoreCase))
      return new MailboxAccount();
    return SelectedMailbox;
  }

  private void ApplyProviderPreset() {
    if (MailProvider.IsPst(EditorProvider.Id)) {
      EditorCertifiedKind = ChoiceRow.Certified(MailCertifiedKind.Ordinary);
      NotifyStoreUi();
      UpdateAuthUi();
      return;
    }

    var box = new MailboxAccount {
      Provider = EditorProvider.Id,
      IncomingProtocol = EditorIncomingProtocol.Id,
      CertifiedKind = EditorCertifiedKind.Id
    };
    MailProvider.Apply(box);
    EditorIncomingHost = box.ImapHost;
    EditorIncomingPort = box.ImapPort;
    EditorIncomingSecurity = ChoiceRow.Security(box.IncomingSecurity);
    EditorSmtpHost = box.SmtpHost;
    EditorSmtpPort = box.SmtpPort;
    EditorSmtpSecurity = ChoiceRow.Security(box.SmtpSecurity);
    EditorCertifiedKind = ChoiceRow.Certified(box.CertifiedKind);
    NotifyStoreUi();
  }

  private void UpdateAuthUi() {
    var provider = MailProvider.Normalize(EditorProvider.Id);
    ShowOAuthButtons = MailProvider.UsesOAuth(provider);
    ShowGoogleSignIn = provider == MailProvider.Gmail;
    ShowMicrosoftSignIn = provider == MailProvider.Outlook;
    var oauth = _pendingOauth is not null
      || (SelectedMailbox is not null && MailAuthKind.IsOAuth(SelectedMailbox.AuthKind));
    ShowPasswordFields = ShowServerFields && (provider != MailProvider.Outlook || !oauth);
    OauthHint = provider == MailProvider.Gmail || provider == MailProvider.Outlook
      ? Copy.IdentityHubHint
      : MailCertifiedKind.TracksReceipts(EditorCertifiedKind.Id) || MailProvider.IsPec(provider)
          ? Copy.PecHint
          : MailProvider.IsLocalBucket(provider)
            ? Copy.IdentityHubHint
            : "";
    NotifyStoreUi();
  }

  private void NotifyStoreUi() {
    OnPropertyChanged(nameof(ShowPstFields));
    OnPropertyChanged(nameof(ShowServerFields));
    OnPropertyChanged(nameof(ShowArchiveStore));
    OnPropertyChanged(nameof(ShowCertifiedKind));
  }

  [RelayCommand]
  private async Task BrowseStorePathAsync() {
    var pick = PickStorePathRequested;
    if (pick is null)
      return;
    var path = await pick();
    if (!string.IsNullOrWhiteSpace(path))
      EditorStorePath = path;
  }

  private string GmailHint() {
    var stored = _secrets.Get(FileSecretStore.OAuthClientSecretKey(MailAuthKind.Google));
    var hasSecret = stored.IsSuccess && !string.IsNullOrWhiteSpace(stored.Value);
    return Copy.GmailHintPrefix
      + (hasSecret ? Copy.GmailHintStored : Copy.GmailHintPaste)
      + Copy.GmailHintImap;
  }

  private string OutlookHint() {
    var preview = OAuthClientId.Preview(EditorMicrosoftClientId);
    var usingId = string.IsNullOrEmpty(preview)
      ? Copy.OutlookHintGuid
      : string.Format(Copy.OutlookHintNamed, preview);
    return usingId + Copy.OutlookHintPasswords;
  }

  partial void OnEditorGoogleClientIdChanged(string value) {
    if (ShowGoogleSignIn)
      UpdateAuthUi();
  }

  partial void OnEditorMicrosoftClientIdChanged(string value) {
    if (ShowMicrosoftSignIn)
      UpdateAuthUi();
  }

  private void PersistClientIds(Configuration configuration) {
    configuration.GoogleClientId = OAuthClientId.Normalize(EditorGoogleClientId);
    configuration.MicrosoftClientId = OAuthClientId.Normalize(EditorMicrosoftClientId);
  }

  private void PersistPstStorePath(MailboxAccount box, string path) {
    if (string.IsNullOrWhiteSpace(path) || box.StorePath.Equals(path, StringComparison.OrdinalIgnoreCase))
      return;
    box.StorePath = path;
    var configuration = _files.Current;
    var stored = configuration.FindMailbox(box.Id);
    if (stored is not null)
      stored.StorePath = path;
    configuration.EnsureDefaults();
    _files.Save(configuration);
    var notice = (SessionFor(box) as PstMailSession)?.LastNotice;
    Dispatcher.UIThread.Post(() => {
      if (SelectedMailbox?.Id == box.Id)
        EditorStorePath = path;
      if (!string.IsNullOrWhiteSpace(notice))
        Status = notice;
    });
  }

  private void PersistGoogleClientSecret() {
    var secret = OAuthClientSecret.Normalize(EditorGoogleClientSecret);
    if (string.IsNullOrWhiteSpace(secret) && EditorGoogleClientId.TrimStart().StartsWith('{'))
      secret = OAuthClientSecret.Normalize(EditorGoogleClientId);
    if (string.IsNullOrWhiteSpace(secret))
      return;
    _secrets.Put(FileSecretStore.OAuthClientSecretKey(MailAuthKind.Google), secret);
  }

  private string StoredGoogleClientSecret() {
    var stored = _secrets.Get(FileSecretStore.OAuthClientSecretKey(MailAuthKind.Google));
    return stored.IsSuccess ? stored.Value ?? "" : "";
  }

  private void ReloadMailboxes() {
    Mailboxes.Clear();
    foreach (var box in _files.Current.Mailboxes)
      Mailboxes.Add(box);
    DropOrdinaryReceiptWaits();
    var selected = _files.Current.FindMailbox(_files.Current.SelectedMailboxId);
    SelectedMailbox = selected is null
      ? Mailboxes.FirstOrDefault()
      : Mailboxes.FirstOrDefault(m => m.Id == selected.Id);
    RebuildArchiveStoreChoices();
    RebuildFolderTree();
  }

  private void RebuildArchiveStoreChoices() {
    var keep = EditorArchiveStore?.Id ?? "";
    ArchiveStoreChoices.Clear();
    ArchiveStoreChoices.Add(new ChoiceRow { Id = "", Title = Copy.LocalStoreAppData });
    foreach (var box in Mailboxes.Where(m => m.IsLocalStore))
      ArchiveStoreChoices.Add(new ChoiceRow { Id = box.Id, Title = box.Label });
    EditorArchiveStore = ArchiveStoreChoices.FirstOrDefault(c =>
      c.Id.Equals(keep, StringComparison.OrdinalIgnoreCase))
      ?? ArchiveStoreChoices[0];
  }

  private void RebuildFolderTree() {
    _syncingTree = true;
    EnsureAllEmailsNode();
    var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var byId = FolderTree
      .Where(n => n.Mailbox is not null)
      .ToDictionary(n => n.Mailbox!.Id, StringComparer.OrdinalIgnoreCase);
    var index = 1;
    foreach (var box in Mailboxes) {
      keep.Add(box.Id);
      if (!byId.TryGetValue(box.Id, out var node)) {
        node = FolderNodeViewModel.Account(box, SavedFolderExpanded(box, null));
        FolderTree.Insert(index, node);
      }
      else {
        node.Mailbox = box;
        var current = index < FolderTree.Count ? FolderTree[index] : null;
        if (!ReferenceEquals(current, node)) {
          FolderTree.Remove(node);
          FolderTree.Insert(Math.Min(index, FolderTree.Count), node);
        }
      }

      if (_quotaByMailbox.TryGetValue(box.Id, out var quota)) {
        node.Quota = quota;
        node.NotifyQuota();
      }
      else
        node.NotifyCounts();

      SyncFolderChildren(node, box);
      index++;
    }

    for (var i = FolderTree.Count - 1; i >= 0; i--) {
      var node = FolderTree[i];
      if (node.IsAllEmails)
        continue;
      var id = node.Mailbox?.Id;
      if (id is null || !keep.Contains(id))
        FolderTree.RemoveAt(i);
    }

    RefreshAllEmailsCounts();
    var selected = SnapshotFolderSelection();
    var selectedBoxId = SelectedFolderNode?.IsAllEmails == true
      ? FolderNodeViewModel.AllEmailsId
      : SelectedFolderNode?.Mailbox?.Id ?? SelectedMailbox?.Id;
    var selectedFolder = SelectedFolderNode?.IsAllEmails == true
      ? FolderNodeViewModel.AllEmailsId
      : SelectedFolderNode?.Folder?.FullName ?? SelectedFolder?.FullName;
    SelectedFolderNode = FindTreeNode(selectedBoxId, selectedFolder)
      ?? FolderNodeFor(SelectedMailbox, "inbox")
      ?? FolderTree.FirstOrDefault(n => n.Mailbox?.Id == SelectedMailbox?.Id)?.Children.FirstOrDefault()
      ?? FolderTree.FirstOrDefault(n => n.Mailbox?.Id == SelectedMailbox?.Id)
      ?? AllEmailsNode();
    var selectionChanged = RemapFolderSelection(selected);
    _syncingTree = false;
    if (selectionChanged)
      RestoreFolderTreeSelection();
  }

  private void EnsureAllEmailsNode() {
    var existing = AllEmailsNode();
    if (existing is null) {
      var folder = new FolderRowViewModel {
        FullName = FolderNodeViewModel.AllEmailsId,
        Name = Copy.AllInboxes
      };
      FolderTree.Insert(0, FolderNodeViewModel.AllEmails(folder));
      return;
    }

    if (!ReferenceEquals(FolderTree[0], existing)) {
      FolderTree.Remove(existing);
      FolderTree.Insert(0, existing);
    }

    if (existing.Folder is { } row)
      row.Name = Copy.AllInboxes;
    existing.NotifyCounts();
  }

  private FolderNodeViewModel? AllEmailsNode() =>
    FolderTree.FirstOrDefault(n => n.IsAllEmails);

  private void RefreshAllEmailsCounts() {
    var node = AllEmailsNode();
    if (node?.Folder is null)
      return;
    var total = 0;
    var unread = 0;
    foreach (var box in Mailboxes) {
      var inbox = InboxOf(box);
      if (inbox is null)
        continue;
      total += inbox.Total;
      unread += inbox.Unread;
    }

    node.Folder.Total = total;
    node.Folder.Unread = unread;
    node.Folder.Name = Copy.AllInboxes;
    node.NotifyCounts();
  }

  private List<(string MailboxId, string? Folder)> SnapshotFolderSelection() {
    var nodes = SelectedFolderNodes.Count > 0
      ? SelectedFolderNodes
      : SelectedFolderNode is { } one ? [one] : [];
    var keys = new List<(string MailboxId, string? Folder)>();
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var node in nodes) {
      if (node.IsAllEmails) {
        if (!seen.Add(FolderNodeViewModel.AllEmailsId))
          continue;
        keys.Add((FolderNodeViewModel.AllEmailsId, FolderNodeViewModel.AllEmailsId));
        continue;
      }

      var boxId = node.Mailbox?.Id;
      if (string.IsNullOrWhiteSpace(boxId))
        continue;
      var folder = node.Folder?.FullName;
      var key = boxId + "\n" + (folder ?? "");
      if (!seen.Add(key))
        continue;
      keys.Add((boxId, folder));
    }

    return keys;
  }

  /// <summary>
  /// Remaps selection to current tree nodes. Returns true when TreeView selection restore is required.
  /// </summary>
  private bool RemapFolderSelection(IReadOnlyList<(string MailboxId, string? Folder)> keys) {
    var next = new List<FolderNodeViewModel>();
    var seen = new HashSet<FolderNodeViewModel>();
    foreach (var (mailboxId, folder) in keys) {
      var node = FindTreeNode(mailboxId, folder);
      if (node is null || !seen.Add(node))
        continue;
      next.Add(node);
    }

    if (SelectedFolderNode is not null && seen.Add(SelectedFolderNode))
      next.Insert(0, SelectedFolderNode);
    else if (SelectedFolderNode is null && next.Count > 0)
      SelectedFolderNode = next[0];

    var unchanged = SelectedFolderNodes.Count == next.Count
      && SelectedFolderNodes.Zip(next).All(pair => ReferenceEquals(pair.First, pair.Second));
    if (unchanged)
      return false;

    SelectedFolderNodes.Clear();
    foreach (var node in next)
      SelectedFolderNodes.Add(node);
    return true;
  }

  /// <summary>
  /// Incrementally syncs folder nodes under an account: add / remove / reparent / reorder without Children.Clear().
  /// </summary>
  private void SyncFolderChildren(FolderNodeViewModel account, MailboxAccount box) {
    var rows = FoldersFor(box);
    var known = rows.Select(r => r.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var layout = MailFolderLayout.For(box);
    var expand = SnapshotFolderExpand(account.Children);
    var map = new Dictionary<string, FolderNodeViewModel>(StringComparer.OrdinalIgnoreCase);
    CollectFolderNodes(account.Children, map);

    foreach (var orphan in map.Keys.Where(name => !known.Contains(name)).ToList()) {
      DetachFolderNode(account, map[orphan]);
      map.Remove(orphan);
    }

    foreach (var folder in rows) {
      if (map.TryGetValue(folder.FullName, out var child)) {
        child.Mailbox = box;
      }
      else {
        var expanded = expand.TryGetValue(folder.FullName, out var keep)
          ? keep
          : SavedFolderExpanded(box, folder.FullName);
        child = FolderNodeViewModel.ForFolder(box, folder, expanded);
        map[folder.FullName] = child;
      }

      child.RetentionDays = MailRetention.DaysFor(box.Id, folder.FullName, _files.Current.Retention);
      child.NotifyCounts();
    }

    var desired = new Dictionary<string, List<FolderNodeViewModel>>(StringComparer.OrdinalIgnoreCase) {
      [""] = []
    };
    foreach (var folder in rows)
      desired[folder.FullName] = [];

    foreach (var folder in rows
      .OrderBy(f => MailFolderRole.SortKey(f.Name, f.FullName))
      .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)) {
      var child = map[folder.FullName];
      var parentPath = MailFolderRole.DisplayParent(
        folder.Name,
        folder.FullName,
        known,
        layout,
        folder.Delimiter);
      var parentKey = parentPath is not null && map.ContainsKey(parentPath) ? parentPath : "";
      desired[parentKey].Add(child);
    }

    foreach (var folder in rows) {
      var child = map[folder.FullName];
      var parentPath = MailFolderRole.DisplayParent(
        folder.Name,
        folder.FullName,
        known,
        layout,
        folder.Delimiter);
      var desiredParent = parentPath is not null && map.TryGetValue(parentPath, out var parent)
        ? parent
        : account;
      var currentParent = FindFolderParent(account, child);
      if (currentParent is not null && !ReferenceEquals(currentParent, desiredParent))
        currentParent.Children.Remove(child);
    }

    SyncOrderedChildren(account.Children, desired[""]);
    foreach (var folder in rows)
      SyncOrderedChildren(map[folder.FullName].Children, desired[folder.FullName]);

    account.NotifyCounts();
  }

  private static void CollectFolderNodes(
    IEnumerable<FolderNodeViewModel> nodes,
    IDictionary<string, FolderNodeViewModel> map) {
    foreach (var node in nodes) {
      if (node.Folder?.FullName is { Length: > 0 } name)
        map[name] = node;
      CollectFolderNodes(node.Children, map);
    }
  }

  private static void DetachFolderNode(FolderNodeViewModel root, FolderNodeViewModel target) {
    if (root.Children.Remove(target))
      return;
    foreach (var child in root.Children.ToList())
      DetachFolderNode(child, target);
  }

  private static FolderNodeViewModel? FindFolderParent(FolderNodeViewModel root, FolderNodeViewModel target) {
    foreach (var child in root.Children) {
      if (ReferenceEquals(child, target))
        return root;
      var nested = FindFolderParent(child, target);
      if (nested is not null)
        return nested;
    }

    return null;
  }

  private static void SyncOrderedChildren(
    ObservableCollection<FolderNodeViewModel> target,
    IReadOnlyList<FolderNodeViewModel> desired) {
    for (var i = target.Count - 1; i >= 0; i--) {
      if (!ContainsRef(desired, target[i]))
        target.RemoveAt(i);
    }

    for (var i = 0; i < desired.Count; i++) {
      var want = desired[i];
      var at = IndexOfRef(target, want);
      if (at < 0)
        target.Insert(i, want);
      else if (at != i)
        target.Move(at, i);
    }
  }

  private static bool ContainsRef(IReadOnlyList<FolderNodeViewModel> list, FolderNodeViewModel node) {
    for (var i = 0; i < list.Count; i++) {
      if (ReferenceEquals(list[i], node))
        return true;
    }

    return false;
  }

  private static int IndexOfRef(IList<FolderNodeViewModel> list, FolderNodeViewModel node) {
    for (var i = 0; i < list.Count; i++) {
      if (ReferenceEquals(list[i], node))
        return i;
    }

    return -1;
  }

  private bool SavedFolderExpanded(MailboxAccount box, string? folder) =>
    _files.Current.Layout.IsFolderExpanded(box.Id, folder);

  private static Dictionary<string, bool> SnapshotFolderExpand(IEnumerable<FolderNodeViewModel> nodes) {
    var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    Walk(nodes);
    return map;

    void Walk(IEnumerable<FolderNodeViewModel> list) {
      foreach (var node in list) {
        if (node.Folder?.FullName is { Length: > 0 } name)
          map[name] = node.IsExpanded;
        Walk(node.Children);
      }
    }
  }

  private FolderNodeViewModel? FindTreeNode(string? mailboxId, string? folder) {
    if (string.Equals(mailboxId, FolderNodeViewModel.AllEmailsId, StringComparison.OrdinalIgnoreCase)
        || string.Equals(folder, FolderNodeViewModel.AllEmailsId, StringComparison.OrdinalIgnoreCase))
      return AllEmailsNode();
    if (string.IsNullOrWhiteSpace(mailboxId))
      return null;
    var account = FolderTree.FirstOrDefault(n => n.Mailbox?.Id == mailboxId);
    if (account is null)
      return null;
    if (string.IsNullOrWhiteSpace(folder))
      return account.Children.FirstOrDefault() ?? account;
    return FindFolderNode(account, folder)
      ?? account.Children.FirstOrDefault()
      ?? account;
  }

  private static bool IsAllEmailsFolder(FolderRowViewModel? folder) =>
    folder?.FullName.Equals(FolderNodeViewModel.AllEmailsId, StringComparison.OrdinalIgnoreCase) == true;

  private static FolderNodeViewModel? FindFolderNode(FolderNodeViewModel node, string folder) {
    if (node.Folder?.FullName.Equals(folder, StringComparison.OrdinalIgnoreCase) == true)
      return node;
    foreach (var child in node.Children) {
      var hit = FindFolderNode(child, folder);
      if (hit is not null)
        return hit;
    }

    return null;
  }

  private FolderNodeViewModel? FolderNodeFor(MailboxAccount? box, string kind) {
    if (box is null)
      return null;
    var account = FolderTree.FirstOrDefault(n => n.Mailbox?.Id == box.Id);
    if (account is null)
      return null;
    return FindKindNode(account, kind);
  }

  private static FolderNodeViewModel? FindKindNode(FolderNodeViewModel node, string kind) {
    if (node.Folder is { } folder && MailFolderRole.Kind(folder.Name, folder.FullName) == kind)
      return node;
    foreach (var child in node.Children) {
      var hit = FindKindNode(child, kind);
      if (hit is not null)
        return hit;
    }

    return null;
  }

  private async Task LoadFoldersAsync(
    MailboxAccount box,
    IMailSession session,
    CancellationToken token,
    bool openSelectedFolder = true) {
    Result<IReadOnlyList<MailFolderInfo>>? result = null;
    for (var attempt = 0; attempt < 3; attempt++) {
      result = await session.ListFoldersAsync(token).ConfigureAwait(false);
      if (result.IsSuccess && result.Value is { Count: > 0 })
        break;
      if (attempt < 2)
        await Task.Delay(TimeSpan.FromMilliseconds(400 * (attempt + 1)), token).ConfigureAwait(false);
    }

    if (result is null || !result.IsSuccess || result.Value is null || result.Value.Count == 0) {
      var archiveNames = _archive.ListFolders(box.Id);
      if (archiveNames.Count > 0) {
        result = Result<IReadOnlyList<MailFolderInfo>>.Ok(
          archiveNames.Select(name => new MailFolderInfo {
            Name = MailFolderRole.DisplayName(null, name),
            FullName = name
          }).ToList());
      }
      else if (result is null || !result.IsSuccess) {
        await UiAsync(() => Status = result is null
          ? "Could not list folders."
          : string.Join(" ", result.Messages)).ConfigureAwait(false);
        return;
      }
    }

    var loadFolder = "";
    await UiAsync(() => loadFolder = ApplyFolderList(box, result.Value ?? [])).ConfigureAwait(false);
    // Background folder reconcile must not cancel an in-flight message load / steal the open folder.
    if (openSelectedFolder && !string.IsNullOrWhiteSpace(loadFolder))
      KickFolderLoad(loadFolder);

    await RefreshQuotaAsync(box, session, token).ConfigureAwait(false);
  }

  /// <summary>
  /// Applies folder rows from Api sync snapshot or a live list. Returns selected folder full name when this mailbox is selected.
  /// When the folder set is unchanged, updates unread/total in place so the sidebar TreeView does not rebuild/jump.
  /// </summary>
  private string ApplyFolderList(
    MailboxAccount box,
    IReadOnlyList<MailFolderInfo> folders,
    bool preserveMissing = false) {
    var fromArchive = MailFolderLayout.For(box).PreferGmailSystemPaths;
    if (fromArchive)
      EnsureArchive(box.Id);
    var infos = folders
      .Select(folder => {
        var counts = _archive.FolderCounts(box.Id, folder.FullName);
        var authoritative = fromArchive
          || _catalogFolders.Contains(CatalogKey(box.Id, folder.FullName));
        var resolved = MailFolderStats.ResolveListedCounts(
          folder.Total,
          folder.Unread,
          counts.Total,
          counts.Unread,
          authoritative);

        return new MailFolderInfo {
          FullName = folder.FullName,
          Name = folder.Name,
          Unread = resolved.Unread,
          Total = resolved.Total,
          Delimiter = folder.Delimiter,
          CanCreateChildren = folder.CanCreateChildren
        };
      })
      .ToList();
    var apply = MergeFolderRows(box.Id, infos, preserveMissing);
    if (apply == FolderRowsApply.Unchanged)
      return SelectedMailbox?.Id == box.Id ? SelectedFolder?.FullName ?? "" : "";
    if (apply == FolderRowsApply.CountsUpdated)
      return SelectedMailbox?.Id == box.Id ? SelectedFolder?.FullName ?? "" : "";

    var account = FolderTree.FirstOrDefault(n =>
      n.Mailbox is { } bound && bound.Id.Equals(box.Id, StringComparison.OrdinalIgnoreCase));
    if (account is null) {
      RebuildFolderTree();
    }
    else {
      _syncingTree = true;
      var selected = SnapshotFolderSelection();
      SyncFolderChildren(account, box);
      RefreshAllEmailsCounts();
      var selectedBoxId = SelectedFolderNode?.IsAllEmails == true
        ? FolderNodeViewModel.AllEmailsId
        : SelectedFolderNode?.Mailbox?.Id ?? SelectedMailbox?.Id;
      var selectedFolder = SelectedFolderNode?.IsAllEmails == true
        ? FolderNodeViewModel.AllEmailsId
        : SelectedFolderNode?.Folder?.FullName ?? SelectedFolder?.FullName;
      SelectedFolderNode = FindTreeNode(selectedBoxId, selectedFolder)
        ?? FolderNodeFor(box, "inbox")
        ?? account.Children.FirstOrDefault()
        ?? account
        ?? AllEmailsNode();
      var selectionChanged = RemapFolderSelection(selected);
      _syncingTree = false;
      if (selectionChanged)
        RestoreFolderTreeSelection();
    }

    if (SelectedMailbox?.Id != box.Id)
      return "";
    SyncFoldersCollection(box);
    var wanted = SelectedFolderNode?.Mailbox?.Id == box.Id ? SelectedFolderNode.Folder?.FullName : null;
    var mergedRows = FoldersFor(box);
    _suppressFolderLoad = true;
    try {
      SelectedFolder = mergedRows.FirstOrDefault(f => f.FullName.Equals(wanted, StringComparison.OrdinalIgnoreCase))
        ?? InboxOf(box)
        ?? mergedRows.FirstOrDefault();
    }
    finally {
      _suppressFolderLoad = false;
    }

    return SelectedFolder?.FullName ?? "";
  }

  private enum FolderRowsApply {
    Unchanged,
    CountsUpdated,
    StructureChanged
  }

  /// <summary>
  /// Merges Api folder rows via FolderTreeModel Strategy (Snapshot vs Live).
  /// </summary>
  private FolderRowsApply MergeFolderRows(
    string mailboxId,
    IReadOnlyList<MailFolderInfo> next,
    bool preserveMissing = false) {
    EnsureMailWorkspace();
    if (_workspace!.Tree.FoldersFor(mailboxId).Count == 0
        && _foldersByMailbox.TryGetValue(mailboxId, out var seeded)
        && seeded.Count > 0)
      _workspace.Tree.Replace(mailboxId, seeded);

    var merge = preserveMissing
      ? _workspace.Tree.ApplySnapshot(mailboxId, next)
      : _workspace.Tree.ApplyLiveList(mailboxId, next);
    _foldersByMailbox[mailboxId] = _workspace.Tree.MutableFolders(mailboxId);
    return merge switch {
      Mail.FolderTree.FolderMergeResult.StructureChanged => FolderRowsApply.StructureChanged,
      Mail.FolderTree.FolderMergeResult.CountsUpdated => NotifyCountsAndReturn(),
      _ => FolderRowsApply.Unchanged
    };

    FolderRowsApply NotifyCountsAndReturn() {
      NotifyFolderCounts();
      return FolderRowsApply.CountsUpdated;
    }
  }

  private async Task RefreshQuotaAsync(MailboxAccount box, IMailSession session, CancellationToken token) {
    if (box.IsLocalStore)
      return;
    var quota = await session.GetQuotaAsync(token).ConfigureAwait(false);
    if (quota.IsSuccess && quota.Value is { } info)
      await UiAsync(() => ApplyMailboxQuota(box, info)).ConfigureAwait(false);
    // Do not flip NeedsReauth from quota alone - host sync status owns that flag.
    // A startup race (Hub refresh still settling) must not block later quota retries.
  }

  private void ApplyMailboxQuota(MailboxAccount box, MailboxQuota info) {
    _quotaByMailbox[box.Id] = info;
    var node = FolderTree.FirstOrDefault(n => n.Mailbox?.Id == box.Id);
    if (node is null)
      return;
    node.Quota = info;
    node.NotifyQuota();
  }

  private void NoteMailboxAuthFailure(MailboxAccount box, IEnumerable<string> messages) {
    var text = string.Join("; ", messages);
    if (!MailAuthFailure.IsPermanent(text))
      return;
    if (box.NeedsReauth)
      return;
    box.NeedsReauth = true;
    var node = FolderTree.FirstOrDefault(n => n.Mailbox?.Id == box.Id);
    node?.NotifyCounts();
    NotifyFolderCommands();
  }

  private void SyncFoldersCollection(MailboxAccount box) {
    Folders.Clear();
    foreach (var folder in FoldersFor(box))
      Folders.Add(folder);
  }

  private List<FolderRowViewModel> FoldersFor(MailboxAccount? box) {
    if (box is null)
      return [];
    return _foldersByMailbox.TryGetValue(box.Id, out var rows) ? rows : [];
  }

  private FolderRowViewModel? TrashFolderOf(MailboxAccount? box) {
    if (box is null)
      return null;
    return FoldersFor(box)
      .Concat(Folders)
      .FirstOrDefault(f => MailRetention.IsTrash(f.Name, f.FullName));
  }

  private async Task<string?> EnsureTrashFolderAsync(MailboxAccount box, CancellationToken token) {
    var existing = TrashFolderOf(box);
    if (existing is not null)
      return existing.FullName;
    var session = SessionFor(box);
    if (session is not { IsConnected: true, SupportsFolders: true })
      return null;
    var created = await session.CreateFolderAsync(MailRetention.TrashFolder, null, token);
    if (!created.IsSuccess)
      created = await session.CreateFolderAsync("Trash", null, token);
    if (created.IsSuccess)
      await LoadFoldersAsync(box, session, token);
    return TrashFolderOf(box)?.FullName
      ?? (created.IsSuccess ? MailRetention.TrashFolder : null);
  }

  private IReadOnlyList<MailRule> ActiveRules() =>
    _files.Current.Rules ?? [];

  public IReadOnlyList<(string Name, string FullName)> FoldersForRules(string mailboxId) {
    if (string.IsNullOrWhiteSpace(mailboxId))
      return [];
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var rows = new List<(string Name, string FullName)>();
    void Add(string name, string full) {
      if (string.IsNullOrWhiteSpace(full) || !seen.Add(full.Trim()))
        return;
      rows.Add((name.Trim(), full.Trim()));
    }

    var box = Mailboxes.FirstOrDefault(m => m.Id.Equals(mailboxId, StringComparison.OrdinalIgnoreCase));
    foreach (var folder in FoldersFor(box))
      Add(folder.Name, folder.FullName);

    return rows;
  }

  public async Task EnsureFoldersForRulesAsync(string mailboxId) {
    var box = Mailboxes.FirstOrDefault(m => m.Id.Equals(mailboxId, StringComparison.OrdinalIgnoreCase));
    if (box is null)
      return;
    await ConnectMailboxCoreAsync(box, PasswordFor(box), CancellationToken.None);
    if (FoldersFor(box).Count > 0)
      return;
    if (SessionFor(box) is { IsConnected: true } live)
      await LoadFoldersAsync(box, live, CancellationToken.None);
  }

  public Task<string> RunAllRulesAsync() =>
    RunAllRulesAsync(MailPolicyScope.Server);

  public async Task<string> RunAllRulesAsync(MailPolicyScope scope) {
    var localOnly = scope == MailPolicyScope.Client;
    var rules = MailRuleEngine.Ready(ActiveRules())
      .Where(r => AppConfigurationService.IsClientMailbox(r.MailboxId, _files.Current.Mailboxes) == localOnly)
      .ToList();
    if (rules.Count == 0)
      return Copy.RulesNone;

    if (!localOnly) {
      var api = ApiClient();
      if (api is null || !Mailboxes.Any(box => !box.IsLocalStore))
        return "No server mailboxes for Api rules.";
      var pass = await api.RunPassAsync().ConfigureAwait(false);
      if (!pass.IsSuccess) {
        var fail = string.Join(" ", pass.Messages);
        Status = fail;
        return fail;
      }

      var line = PassStatusLine(pass, "Rules ran on Postclient Api.");
      Status = line;
      return line;
    }

    var matched = 0;
    foreach (var box in Mailboxes.Where(b => b.IsLocalStore).ToList()) {
      if (!rules.Any(r => MailRuleEngine.TargetsMailbox(r, box.Id)))
        continue;
      await EnsureFoldersForRulesAsync(box.Id);
      foreach (var rule in rules.Where(r => MailRuleEngine.TargetsMailbox(r, box.Id)))
        await EnsureFoldersForRulesAsync(MailRuleEngine.FolderMailbox(rule));
      var session = SessionFor(box);
      var folders = FoldersForRules(box.Id);
      var names = folders.Select(f => f.FullName).ToList();
      foreach (var extra in _archive.ListFolders(box.Id)) {
        if (!names.Any(n => n.Equals(extra, StringComparison.OrdinalIgnoreCase)))
          names.Add(extra);
      }

      foreach (var folder in names) {
        var headers = _archive.ListFolder(box.Id, folder).Select(MailArchiveMap.ToHeader).ToList();
        if (headers.Count == 0)
          continue;
        matched += await ApplyRulesToFolderAsync(box, session, folder, headers, folders, CancellationToken.None);
      }
    }

    RefreshOpenList();
    var localLine = string.Format(Copy.RulesRan, matched);
    Status = localLine;
    return localLine;
  }

  private async Task ApplyIncomingRulesAsync(
    string folder,
    IReadOnlyList<MailMessageHeader> headers,
    CancellationToken token) {
    var box = SelectedMailbox;
    if (box is null || !box.IsLocalStore)
      return;
    foreach (var rule in MailRuleEngine.Ready(ActiveRules()).Where(r => MailRuleEngine.TargetsMailbox(r, box.Id)))
      await EnsureFoldersForRulesAsync(MailRuleEngine.FolderMailbox(rule));
    await ApplyRulesToFolderAsync(box, ActiveSession, folder, headers, FoldersForRules(box.Id), token);
  }

  private async Task<int> ApplyRulesToFolderAsync(
    MailboxAccount box,
    IMailSession? session,
    string folder,
    IReadOnlyList<MailMessageHeader> headers,
    IReadOnlyList<(string Name, string FullName)> folders,
    CancellationToken token) {
    var local = box.IsLocalStore;
    var rules = MailRuleEngine.Ready(ActiveRules())
      .Where(r => AppConfigurationService.IsClientMailbox(r.MailboxId, _files.Current.Mailboxes) == local)
      .ToList();
    if (rules.Count == 0 || headers.Count == 0)
      return 0;
    var moves = new Dictionary<string, List<uint>>(StringComparer.OrdinalIgnoreCase);
    var copies = new Dictionary<(string MailboxId, string Folder), List<uint>>();
    var read = new List<uint>();
    var flagged = new List<uint>();
    var touched = new HashSet<uint>();
    foreach (var header in headers) {
      foreach (var rule in rules) {
        var destFolders = DestFoldersFor(rule, box.Id, folders);
        if (!MailRuleEngine.CanApply(rule, box.Id, destFolders))
          continue;
        var body = _archive.MessageBody(box.Id, folder, header.Id);
        if (!MailRuleEngine.Matches(rule, header.From, "", header.Subject, body, header.HasAttachments))
          continue;
        touched.Add(header.Id);
        if (rule.Action == MailRuleAction.Delete) {
          var trash = MailRetention.ResolveTrash(folders);
          if (!string.IsNullOrWhiteSpace(trash))
            AddUid(moves, trash, header.Id);
        }
        else if (rule.Action == MailRuleAction.Move) {
          var dest = MailRuleEngine.ExactFolder(rule.Folder, destFolders);
          var destBox = MailRuleEngine.FolderMailbox(rule);
          if (!string.IsNullOrWhiteSpace(dest)) {
            if (destBox.Equals(box.Id, StringComparison.OrdinalIgnoreCase)) {
              if (!dest.Equals(folder, StringComparison.OrdinalIgnoreCase))
                AddUid(moves, dest, header.Id);
            }
            else
              AddCopy(copies, destBox, dest, header.Id);
          }
        }

        if (rule.Action == MailRuleAction.MarkRead)
          read.Add(header.Id);
        if (rule.Action == MailRuleAction.Flag)
          flagged.Add(header.Id);
        if (rule.Action == MailRuleAction.Label && !string.IsNullOrWhiteSpace(rule.Label))
          _archive.AddLabel(box.Id, folder, header.Id, rule.Label);
        if (rule.Stop)
          break;
      }
    }

    var movedIds = moves.SelectMany(p => p.Value).ToHashSet();
    foreach (var pair in copies)
      foreach (var id in pair.Value)
        movedIds.Add(id);
    read.RemoveAll(movedIds.Contains);
    flagged.RemoveAll(movedIds.Contains);
    if (session is { IsConnected: true, SupportsFolders: true }) {
      foreach (var pair in moves) {
        var moved = await session.MoveMessagesAsync(folder, pair.Value, pair.Key, token);
        if (moved.IsSuccess)
          _archive.RelocateUids(box.Id, folder, pair.Key, pair.Value);
      }

      if (read.Count > 0) {
        var stored = await session.SetMessageFlagsAsync(
          folder, read, new MailFlagUpdate { Seen = true }, token);
        if (stored.IsSuccess)
          _archive.UpdateFlags(
            box.Id,
            folder,
            headers.Where(h => read.Contains(h.Id))
              .Select(h => (h.Id, true, h.IsFlagged || flagged.Contains(h.Id))));
      }

      if (flagged.Count > 0) {
        var stored = await session.SetMessageFlagsAsync(
          folder, flagged, new MailFlagUpdate { Flagged = true }, token);
        if (stored.IsSuccess)
          _archive.UpdateFlags(
            box.Id,
            folder,
            headers.Where(h => flagged.Contains(h.Id))
              .Select(h => (h.Id, h.IsSeen || read.Contains(h.Id), true)));
      }
    }

    if (copies.Count > 0)
      await CopyRuleMovesAsync(box, session, folder, folders, copies, token);

    return touched.Count;
  }

  private IReadOnlyList<(string Name, string FullName)> DestFoldersFor(
    MailRule rule,
    string sourceId,
    IReadOnlyList<(string Name, string FullName)> sourceFolders) {
    var destId = MailRuleEngine.FolderMailbox(rule);
    if (string.IsNullOrWhiteSpace(destId) || destId.Equals(sourceId, StringComparison.OrdinalIgnoreCase))
      return sourceFolders;
    return FoldersForRules(destId);
  }

  private static void AddCopy(
    Dictionary<(string MailboxId, string Folder), List<uint>> map,
    string mailboxId,
    string folder,
    uint id) {
    var key = (mailboxId, folder);
    if (!map.TryGetValue(key, out var ids)) {
      ids = [];
      map[key] = ids;
    }

    if (!ids.Contains(id))
      ids.Add(id);
  }

  private async Task CopyRuleMovesAsync(
    MailboxAccount source,
    IMailSession? sourceSession,
    string sourceFolder,
    IReadOnlyList<(string Name, string FullName)> sourceFolders,
    Dictionary<(string MailboxId, string Folder), List<uint>> copies,
    CancellationToken token) {
    var copied = new List<uint>();
    foreach (var pair in copies) {
      var destBox = Mailboxes.FirstOrDefault(m => m.Id.Equals(pair.Key.MailboxId, StringComparison.OrdinalIgnoreCase));
      if (destBox is null)
        continue;
      await EnsureFoldersForRulesAsync(destBox.Id);
      foreach (var id in pair.Value) {
        if (!await CopyUidToMailboxAsync(source, sourceSession, destBox, sourceFolder, pair.Key.Folder, id, token))
          continue;
        await RemoveCopiedUidsAsync(source, sourceSession, sourceFolder, [id], token);
        copied.Add(id);
      }
    }

    if (copied.Count == 0)
      return;
    RemoveDroppedRows(source.Id, sourceFolder, copied.Distinct().ToList());
  }

  private async Task<bool> CopyUidToMailboxAsync(
    MailboxAccount source,
    IMailSession? sourceSession,
    MailboxAccount dest,
    string sourceFolder,
    string destFolder,
    uint id,
    CancellationToken token) {
    if (SessionFor(dest) is not { IsConnected: true })
      await ConnectMailboxCoreAsync(dest, PasswordFor(dest), token).ConfigureAwait(false);
    var destSession = SessionFor(dest);
    if (destSession is not { IsConnected: true })
      return false;
    byte[]? eml = null;
    var path = _archive.EmlPath(source.Id, sourceFolder, id)
      ?? MailArchiveLayout.EmlPath(source, Mailboxes, sourceFolder, id);
    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
      eml = await File.ReadAllBytesAsync(path, token);
    else if (sourceSession is { IsConnected: true }) {
      var body = await sourceSession.GetMessageAsync(sourceFolder, id, token);
      if (body.IsSuccess && body.Value?.RawEml is { Length: > 0 } raw)
        eml = raw;
    }

    if (eml is null || eml.Length == 0)
      return false;
    var appended = await destSession.AppendAsync(destFolder, eml, token);
    if (!appended.IsSuccess)
      return false;
    var destUid = appended.Value ?? 0;
    var destPath = destSession is IFileMailStore files
      ? files.MessagePath(destFolder, destUid)
      : MailArchiveLayout.EmlPath(dest, Mailboxes, destFolder, destUid);
    if (destUid > 0 && !string.IsNullOrWhiteSpace(destPath)) {
      Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
      if (!File.Exists(destPath))
        await File.WriteAllBytesAsync(destPath, eml, token);
      try {
        _archive.Open(dest.Id, MailArchiveLayout.DatabasePath(dest, Mailboxes));
        _archive.CopyIndexed(source.Id, sourceFolder, id, dest.Id, destFolder, destPath, destUid);
      }
      catch {
      }
    }

    return true;
  }

  private static void AddUid(Dictionary<string, List<uint>> map, string folder, uint id) {
    if (!map.TryGetValue(folder, out var ids)) {
      ids = [];
      map[folder] = ids;
    }

    if (!ids.Contains(id))
      ids.Add(id);
  }

  private FolderRowViewModel? InboxOf(MailboxAccount box) =>
    FoldersFor(box).FirstOrDefault(f => MailFolderRole.Kind(f.Name, f.FullName) == "inbox")
    ?? FoldersFor(box).FirstOrDefault();

  private IMailSession? ActiveSession =>
    SessionFor(SelectedMailbox);

  private IMailSession? SessionFor(MailboxAccount? box) {
    if (box is null)
      return null;
    lock (_connections)
      return _connections.TryGetValue(box.Id, out var session) ? session : null;
  }

  private IMailSession? SyncSessionFor(MailboxAccount? box) =>
    SessionFor(box);

  private static bool UsesImap(MailboxAccount box) =>
    !box.IsLocalStore && !MailProtocol.IsPop3(box.IncomingProtocol);

  private List<IMailSession> TakeSessions(string? mailboxId = null) {
    var sessions = new List<IMailSession>();
    lock (_connections) {
      if (mailboxId is null) {
        sessions.AddRange(_connections.Values);
        _connections.Clear();
        return sessions;
      }

      if (_connections.Remove(mailboxId, out var ui))
        sessions.Add(ui);
    }

    return sessions;
  }

  private string PasswordFor(MailboxAccount box) {
    if (SelectedMailbox?.Id == box.Id && !string.IsNullOrWhiteSpace(EditorPassword))
      return EditorPassword;
    var stored = _secrets.Get(FileSecretStore.MailboxKey(box.Id));
    return stored.Value ?? "";
  }

  private async Task<bool> ConnectMailboxCoreAsync(MailboxAccount box, string password, CancellationToken token) {
    while (true) {
      token.ThrowIfCancellationRequested();
      lock (_connections) {
        if (_connecting.Add(box.Id))
          break;
      }

      await Task.Delay(50, token).ConfigureAwait(false);
    }

    try {
      if (SessionFor(box) is { IsConnected: true } live) {
        var missingFolders = false;
        await UiAsync(() => missingFolders = !_foldersByMailbox.ContainsKey(box.Id)).ConfigureAwait(false);
        if (missingFolders)
          await LoadFoldersAsync(box, live, token).ConfigureAwait(false);
        else
          await RefreshQuotaAsync(box, live, token).ConfigureAwait(false);
        await FlushPendingFlagsAsync(box).ConfigureAwait(false);
        return true;
      }

      IMailSession session;
      if (box.IsLocalStore)
        session = _sessions.Create(box);
      else {
        var api = ApiClient();
        if (api is null) {
          await UiAsync(() => {
            if (SelectedMailbox?.Id == box.Id)
              Status = "Postclient Api is not running. Start the Api host for IMAP/SMTP mailboxes.";
          }).ConfigureAwait(false);
          return false;
        }

        session = new ServerMailSession(box, _archive, api);
      }

      var connected = await session.ConnectAsync(box, password, token).ConfigureAwait(false);
      if (!connected.IsSuccess) {
        await session.DisposeAsync().ConfigureAwait(false);
        await UiAsync(() => {
          if (SelectedMailbox?.Id == box.Id)
            Status = string.Join(" ", connected.Messages);
        }).ConfigureAwait(false);
        return false;
      }

      IMailSession? previous;
      lock (_connections) {
        _connections.TryGetValue(box.Id, out previous);
        _connections[box.Id] = session;
      }

      await UiAsync(() => {
        if (SelectedMailbox?.Id == box.Id) {
          StartComposeCommand.NotifyCanExecuteChanged();
          NotifyFolderCommands();
        }
      }).ConfigureAwait(false);
      if (previous is not null)
        await previous.DisposeAsync().ConfigureAwait(false);
      if (session is PstMailSession pst)
        pst.StorePathChanged += path => PersistPstStorePath(box, path);
      await LoadFoldersAsync(box, session, token).ConfigureAwait(false);
      await FlushPendingFlagsAsync(box).ConfigureAwait(false);
      await UiAsync(() => {
        if (box.IsLocalStore)
          EnsureIndexing(box.Id);
        StartComposeCommand.NotifyCanExecuteChanged();
        NotifyFolderCommands();
      }).ConfigureAwait(false);
      return true;
    }
    finally {
      lock (_connections)
        _connecting.Remove(box.Id);
    }
  }

  private async Task FlushPendingFlagsAsync(MailboxAccount box) {
    if (!UsesImap(box))
      return;
    var session = SessionFor(box);
    if (session is not { IsConnected: true, SupportsFolders: true })
      return;
    var pending = _archive.ListAllPendingFlags(box.Id);
    foreach (var group in pending.GroupBy(item => item.Folder, StringComparer.OrdinalIgnoreCase)) {
      foreach (var item in group) {
        Result result;
        try {
          result = await session.SetMessageFlagsAsync(
            group.Key,
            [item.Uid],
            new MailFlagUpdate { Seen = item.IsSeen, Flagged = item.IsFlagged },
            CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException) {
          return;
        }

        if (result.IsSuccess)
          _archive.ClearPendingFlags(box.Id, group.Key, [item.Uid]);
      }
    }
  }

  private async Task ConnectIdleMailboxesAsync() {
    var remoteFail = 0;
    string? remoteDetail = null;

    foreach (var box in Mailboxes.ToList()) {
      if (SessionFor(box) is { IsConnected: true })
        continue;
      lock (_connections) {
        if (_connecting.Contains(box.Id))
          continue;
      }
      var oauth = MailAuthKind.IsOAuth(box.AuthKind);
      var password = PasswordFor(box);
      if (!box.IsLocalStore && string.IsNullOrWhiteSpace(password) && !oauth)
        continue;
      try {
        var ok = await ConnectMailboxCoreAsync(box, password, CancellationToken.None).ConfigureAwait(false);
        if (!ok && !box.IsLocalStore) {
          remoteFail++;
          remoteDetail ??= ApiClient() is null
            ? "Postclient Api is not reachable. Start the Api host (UI + Api) for IMAP/SMTP mailboxes."
            : null;
        }
      }
      catch (Exception ex) {
        if (!box.IsLocalStore) {
          remoteFail++;
          remoteDetail ??= ex.Message;
        }
      }
    }

    if (remoteFail > 0 && remoteDetail is not null)
      await UiAsync(() => Status = remoteDetail).ConfigureAwait(false);
  }

  private void ApplyFolderSync(
    string mailboxId,
    string folder,
    MailFolderSync sync,
    bool applyFlags = true) {
    if (!EnsureArchive(mailboxId))
      return;
    var ready = IsInitialSyncComplete(mailboxId);
    _archive.SetKeywordIndexEnabled(mailboxId, ready);
    if (applyFlags && sync.Flags.Count > 0)
      _archive.UpdateFlags(mailboxId, folder, sync.Flags.Select(f => (f.Id, f.IsSeen, f.IsFlagged)));
    _archive.UpsertHeaders(mailboxId, sync.Headers.Select(MailArchiveMap.FromHeader), updateFlags: false);
    if (sync.Present is not null) {
      var keep = sync.Present.ToHashSet();
      var gone = _archive.Uids(mailboxId, folder).Where(uid => !keep.Contains(uid)).ToList();
      if (gone.Count > 0)
        DropArchived(mailboxId, folder, gone);
    }
  }

  private bool EnsureArchive(string mailboxId) {
    if (_archive.TryGet(mailboxId) is not null)
      return true;
    if (Volatile.Read(ref _relocatingArchive) != 0)
      return false;
    var box = MailboxById(mailboxId);
    if (box is null)
      return false;
    try {
      _archive.Open(box.Id, MailArchiveLayout.DatabasePath(box, _files.Current.Mailboxes));
    }
    catch {
      return false;
    }

    return _archive.TryGet(mailboxId) is not null;
  }

  private async Task IngestReceiptFoldersAsync(CancellationToken token) {
    var session = ActiveSession;
    if (session is null || SelectedMailbox is null || !TracksCertifiedReceipts(SelectedMailbox))
      return;
    foreach (var folder in FoldersFor(SelectedMailbox)) {
      var kind = MailFolderRole.Kind(folder.Name, folder.FullName);
      if (kind is not "inbox" and not "receipts")
        continue;
      var listed = await session.ListMessagesAsync(
        folder.FullName,
        _archive.Uids(SelectedMailbox.Id, folder.FullName),
        token);
      if (!listed.IsSuccess)
        continue;
      var sync = listed.Value ?? new MailFolderSync();
      ApplyFolderSync(SelectedMailbox.Id, folder.FullName, sync);
      foreach (var header in sync.Headers)
        ReconcileHeader(header, folder.FullName);
    }
  }

  private void OverlaySentMarks() {
    if (SelectedMailbox is null || !TracksCertifiedReceipts(SelectedMailbox))
      return;
    foreach (var row in Messages) {
      row.Header.DeliveryStatus = _receipts.StatusFor(
        SelectedMailbox.Id,
        row.Header.MessageId,
        row.Header.Subject);
      row.RefreshMarks();
    }
  }

  private void ReconcileHeader(MailMessageHeader header, string folder) {
    if (SelectedMailbox is null)
      return;
    if (TracksCertifiedReceipts(SelectedMailbox)
        && header.EnvelopeKind is EnvelopeKind.PecReceipt or EnvelopeKind.EidasRem)
      _receipts.ApplyEvidence(
        SelectedMailbox.Id,
        header.InReplyTo,
        null,
        header.Subject,
        header.EnvelopeTipo);
    if (TracksCertifiedReceipts(SelectedMailbox) && MailFolderRole.Kind(null, folder) == "sent")
      header.DeliveryStatus = _receipts.StatusFor(SelectedMailbox.Id, header.MessageId, header.Subject);
    else if (string.IsNullOrWhiteSpace(header.DeliveryStatus))
      header.DeliveryStatus = ReceiptStatus.FromTipo(header.EnvelopeTipo);
  }

  private void RebuildVisible() {
    if (SelectedMailbox is null || SelectedFolder is null) {
      VisibleMessages.Clear();
      SelectedMessages.Clear();
      _selectedKeys.Clear();
      SelectedMessage = null;
      NotifyMessageCommands();
      RestoreMessageGridSelection();
      RefreshFolderStats();
      return;
    }

    if (MessageFilter.Trim().Length == 0)
      ApplyVisibleRows([.. Messages]);
    else
      ScheduleSearch(immediate: true);
  }

  private void ScheduleSearch(bool immediate) {
    _search?.Cancel();
    _search?.Dispose();
    var cts = new CancellationTokenSource();
    _search = cts;
    var gen = Interlocked.Increment(ref _searchGen);
    var query = MessageFilter ?? "";
    var mailboxId = SelectedMailbox?.Id;
    var folder = SelectedFolder?.FullName;
    _ = RunSearchAsync(query, mailboxId, folder, gen, immediate, cts.Token);
  }

  private async Task RunSearchAsync(
    string query,
    string? mailboxId,
    string? folder,
    int gen,
    bool immediate,
    CancellationToken token) {
    try {
      var trimmed = query.Trim();
      if (!immediate && trimmed.Length > 0)
        await Task.Delay(280, token).ConfigureAwait(false);
      if (token.IsCancellationRequested || gen != _searchGen)
        return;

      if (trimmed.Length == 0) {
        if (string.IsNullOrWhiteSpace(mailboxId) || string.IsNullOrWhiteSpace(folder)) {
          await Dispatcher.UIThread.InvokeAsync(() => {
            if (gen != _searchGen)
              return;
            VisibleMessages.Clear();
            RefreshFolderStats();
          });
          return;
        }

        await Dispatcher.UIThread.InvokeAsync(() => {
          if (gen != _searchGen)
            return;
          ApplyVisibleRows([.. Messages]);
        });
        return;
      }

      var hits = await Task.Run(() => {
        float[]? vector = null;
        if (_semantic.IsReady && trimmed.Length >= 2)
          vector = _semantic.EmbedQuery(trimmed);
        return _archive.SearchAll(trimmed, vector);
      }, token).ConfigureAwait(false);

      if (token.IsCancellationRequested || gen != _searchGen)
        return;

      await Dispatcher.UIThread.InvokeAsync(() => {
        if (gen != _searchGen)
          return;
        if (!string.Equals(MessageFilter.Trim(), trimmed, StringComparison.Ordinal))
          return;
        var rows = hits
          .Select(hit => new MessageRowViewModel {
            MailboxId = hit.MailboxId,
            Header = MailArchiveMap.ToHeader(hit)
          })
          .ToList();
        PaintSpam(rows);
        ApplyVisibleRows(rows);
      });
    }
    catch (OperationCanceledException) {
    }
  }

  private void ApplyVisibleRows(List<MessageRowViewModel> rows) {
    var keepKeys = _selectedKeys.Count > 0
      ? _selectedKeys.ToHashSet()
      : SelectedMessages.Select(row => row.Key).ToHashSet();
    var keepOneKey = SelectedMessage?.Key;
    _syncingList = true;
    VisibleMessages.Clear();
    try {
      var searching = MessageFilter.Trim().Length > 0;
      if (!searching && (SelectedMailbox is null || SelectedFolder is null))
        return;

      if (!GroupConversations || searching) {
        rows.Sort(CompareRows);
        foreach (var row in rows) {
          row.SetChain(0, 1);
          VisibleMessages.Add(row);
        }
      }
      else {
        var map = rows
          .GroupBy(r => r.Header.Id)
          .ToDictionary(g => g.Key, g => g.First());
        var links = MailChain.Order(rows.Select(ChainItem).ToList(), true);
        if (IsDateSort) {
          if (!_listSortDescending)
            links = MailListOrder.ReverseThreads(links);
        }
        else
          links = MailListOrder.ReorderThreads(links, (a, b) => CompareRows(map[a], map[b]));

        foreach (var link in links) {
          if (!map.TryGetValue(link.Uid, out var row))
            continue;
          row.SetChain(link.Depth, link.Size);
          VisibleMessages.Add(row);
        }
      }

      var keep = MailMessageList.Resolve(keepKeys, VisibleMessages, row => row.Key);
      if (keepOneKey is { } key && keep.All(row => row.Key != key)) {
        var primary = VisibleMessages.FirstOrDefault(row => row.Key == key);
        if (primary is not null)
          keep = [primary, .. keep];
      }

      SetSelectedMessages(keep);
      if (SelectedMessage is { } selected && !VisibleMessages.Any(row => row.Key == selected.Key))
        SelectedMessage = null;
      if (SelectedMessage is { } open && !IsLoadedBody(open.Header))
        _ = OpenMessageAsync(open);
    }
    finally {
      try {
        RefreshFolderStats();
        NotifyMessageCommands();
        RestoreMessageGridSelection();
      }
      finally {
        _syncingList = false;
      }
    }
  }

  private static MailChainItem ChainItem(MessageRowViewModel row) =>
    new() {
      Uid = row.Header.Id,
      MessageId = row.Header.MessageId,
      InReplyTo = row.Header.InReplyTo,
      Date = row.Header.Date
    };

  private bool IsDateSort =>
    string.IsNullOrWhiteSpace(_listSortHeader)
    || _listSortHeader.Equals("Date", StringComparison.OrdinalIgnoreCase);

  private int CompareRows(MessageRowViewModel a, MessageRowViewModel b) {
    var cmp = _listSortHeader switch {
      "Unread" => a.UnreadSort.CompareTo(b.UnreadSort),
      "Flag" => a.FlagSort.CompareTo(b.FlagSort),
      "Priority" => a.PrioritySort.CompareTo(b.PrioritySort),
      "Attachments" => a.AttachmentSort.CompareTo(b.AttachmentSort),
      "Delivery" => a.DeliverySort.CompareTo(b.DeliverySort),
      "Type" => string.Compare(a.Badge, b.Badge, StringComparison.OrdinalIgnoreCase),
      "From" => string.Compare(a.From, b.From, StringComparison.OrdinalIgnoreCase),
      "Label" => string.Compare(a.Labels, b.Labels, StringComparison.OrdinalIgnoreCase),
      "Subject" => string.Compare(a.Subject, b.Subject, StringComparison.OrdinalIgnoreCase),
      "Size" => a.Size.CompareTo(b.Size),
      _ => a.SortDate.CompareTo(b.SortDate)
    };
    if (cmp == 0)
      cmp = a.Header.Id.CompareTo(b.Header.Id);
    return _listSortDescending ? -cmp : cmp;
  }

  private async Task LoadBodyAsync(MailMessageHeader header, CancellationToken token, string? mailboxId = null) {
    var box = Mailboxes.FirstOrDefault(m =>
        m.Id.Equals(mailboxId, StringComparison.OrdinalIgnoreCase))
      ?? SelectedMailbox;
    if (box is null)
      return;
    // Only open an on-disk EML when the archive DB points at it. Layout-path fallback can
    // pick up an orphan file from a recycled UID and show the wrong body (e.g. old Sent).
    MailMessageBody? body = null;
    var eml = _archive.EmlPath(box.Id, header.Folder, header.Id);
    if (!string.IsNullOrWhiteSpace(eml) && File.Exists(eml))
      body = await MimeBody.TryFromEmlAsync(header.Folder, header.Id, eml, token).ConfigureAwait(false);
    if (body is null && SessionFor(box) is { IsConnected: true } session) {
      await UiAsync(() => Status = Copy.OpeningMessage).ConfigureAwait(false);
      var result = await session.GetMessageAsync(header.Folder, header.Id, token).ConfigureAwait(false);
      if (!result.IsSuccess || result.Value is null) {
        await UiAsync(() => Status = string.Join(" ", result.Messages)).ConfigureAwait(false);
        return;
      }

      body = result.Value;
    }

    // Prefer full MIME (HTML + styles) over archive text-only payloads.
    if (body is not null
        && string.IsNullOrWhiteSpace(body.Html)
        && body.RawEml.Length > 0) {
      var fromRaw = await MimeBody.TryFromEmlBytesAsync(
        header.Folder, header.Id, body.RawEml, token, body.Header).ConfigureAwait(false);
      if (fromRaw is not null)
        body = fromRaw;
    }

    if (body is null) {
      await UiAsync(() =>
        Status = "Message is not in the local archive yet. Connect and Get Messages.")
        .ConfigureAwait(false);
      return;
    }

    if (body.Header.HasAttachments)
      header.HasAttachments = true;
    StoreArchivedBody(box.Id, header, body);
    await Dispatcher.UIThread.InvokeAsync(async () => {
      MarkRowAttachments(header);
      var stillSelected = SelectedMessage is not null
        && SelectedMessage.Header.Id == header.Id
        && SelectedMessage.Header.Folder.Equals(header.Folder, StringComparison.OrdinalIgnoreCase);
      if (!stillSelected) {
        if (Status == Copy.OpeningMessage)
          Status = "";
        // Body finished after the user moved on — still keep the Seen mark.
        await MarkOpenedReadAsync(header).ConfigureAwait(true);
        return;
      }

      _reading = body;
      ApplyReading(body);
      if (Status == Copy.OpeningMessage)
        Status = "";
      if (TracksCertifiedReceipts(box)
          && (body.Envelope.Kind == EnvelopeKind.PecReceipt || body.Envelope.Kind == EnvelopeKind.EidasRem)) {
        _receipts.ApplyEvidence(
          box.Id,
          body.Envelope.Msgid,
          body.Envelope.Identificativo,
          body.Envelope.Oggetto,
          body.Envelope.Tipo);
        if (SelectedFolder is not null
            && MailFolderRole.Kind(SelectedFolder.Name, SelectedFolder.FullName) == "sent")
          OverlaySentMarks();
        var explain = ReceiptStatus.Explain(body.Envelope.Tipo);
        if (!string.IsNullOrWhiteSpace(explain))
          Status = explain;
      }

      await MarkOpenedReadAsync(header).ConfigureAwait(true);
      if (_pendingWindow is { } pending
          && pending.Header.Id == header.Id
          && pending.Header.Folder.Equals(header.Folder, StringComparison.OrdinalIgnoreCase)) {
        _pendingWindow = null;
        ShowMessageWindow(body);
      }
    });
  }

  private bool IsLoadedBody(MailMessageHeader header) =>
    _reading is { } body
    && body.Header.Id == header.Id
    && body.Header.Folder.Equals(header.Folder, StringComparison.OrdinalIgnoreCase);

  private void ShowMessageWindow(MailMessageBody body) {
    if (!TryComposeIdentities(out var identities, out var selected) || selected is null)
      return;
    var vm = new MessageWindowViewModel(
      body,
      identities,
      selected,
      UnwrapEnvelope,
      _bodyPreference,
      HtmlEngineReady,
      BlockRemoteContent,
      EnsureComposeSessionAsync);
    vm.ComposeRequested += compose => {
      compose.Sent += RememberSent;
      ComposeRequested?.Invoke(compose);
    };
    MessageWindowRequested?.Invoke(vm);
  }

  private async Task MarkOpenedReadAsync(MailMessageHeader header) {
    var row = Messages.FirstOrDefault(m =>
      m.Header.Id == header.Id
      && m.Header.Folder.Equals(header.Folder, StringComparison.OrdinalIgnoreCase));
    if (row is null || row.Header.IsSeen)
      return;
    NoteUiMailChange();
    var box = MailboxById(row.MailboxId) ?? SelectedMailbox;
    var folder = row.Header.Folder;
    var folderRow = SelectedFolder is { } open
        && open.FullName.Equals(folder, StringComparison.OrdinalIgnoreCase)
      ? open
      : FolderRow(box, folder);
    if (folderRow is not null)
      ApplyUnreadDelta(folderRow, [row], true);
    var flagged = row.Header.IsFlagged;
    row.Header.IsSeen = true;
    row.RefreshMarks();
    var pending = box is not null && UsesImap(box);
    if (box is not null)
      _archive.SetLocalFlags(box.Id, folder, [(row.Header.Id, true, flagged)], pending);
    NotifyFolderCounts();
    RefreshFolderStats();
    var session = SessionFor(box);
    if (session is not { IsConnected: true, SupportsFolders: true })
      return;
    Result result;
    try {
      result = await session.SetMessageFlagsAsync(
        folder,
        [row.Header.Id],
        new MailFlagUpdate { Seen = true },
        CancellationToken.None).ConfigureAwait(true);
    }
    catch (OperationCanceledException) {
      return;
    }

    if (result.IsSuccess) {
      if (box is not null)
        _archive.ClearPendingFlags(box.Id, folder, [row.Header.Id]);
      return;
    }

    if (IsSoftFlagFailure(result))
      return;
    if (folderRow is not null)
      ApplyUnreadDelta(folderRow, [row], false);
    row.Header.IsSeen = false;
    row.RefreshMarks();
    if (box is not null)
      _archive.SetLocalFlags(box.Id, folder, [(row.Header.Id, false, flagged)], pending: false);
    NotifyFolderCounts();
    RefreshFolderStats();
  }

  private static bool IsSoftFlagFailure(Result result) {
    foreach (var message in result.Messages) {
      if (message.Contains("Not connected", StringComparison.OrdinalIgnoreCase)
          || message.Contains("cancel", StringComparison.OrdinalIgnoreCase))
        return true;
    }

    return false;
  }

  private void ApplyReading(MailMessageBody body, bool keepKind = false) {
    var inner = UnwrapEnvelope && body.Envelope.HasInnerMessage;
    ReadingSubject = inner && !string.IsNullOrWhiteSpace(body.InnerSubject)
      ? body.InnerSubject
      : body.Header.Subject;
    ReadingFrom = inner && !string.IsNullOrWhiteSpace(body.InnerFrom)
      ? body.InnerFrom
      : body.Header.From;
    ReadingTo = inner && !string.IsNullOrWhiteSpace(body.InnerTo)
      ? body.InnerTo
      : body.To;
    ReadingCc = inner && !string.IsNullOrWhiteSpace(body.InnerCc)
      ? body.InnerCc
      : body.Cc;
    HasReadingCc = !string.IsNullOrWhiteSpace(ReadingCc);
    ReadingDate = body.Header.Date == DateTimeOffset.MinValue
      ? ""
      : body.Header.Date.ToLocalTime().ToString("f");
    var files = inner ? body.InnerAttachmentFiles : body.AttachmentFiles;
    var html = inner ? body.InnerHtml : body.Html;
    var text = inner ? body.InnerText : body.Text;
    var markup = MessageHtml.HasMarkup(html);
    if (string.IsNullOrWhiteSpace(text))
      text = MessageText.StripHtml(html);
    var inlined = markup
      ? MessageHtml.InlineCid(html, MessageHtml.DataUris(files.Select(f => (f.ContentId, f.ContentType, f.Bytes))))
      : "";
    _readingHasRemoteContent = MessageHtml.HasRemoteContent(inlined.Length > 0 ? inlined : html);
    if (!keepKind)
      _allowRemoteForMessage = false;
    var allowRemote = !BlockRemoteContent || _allowRemoteForMessage;
    if (markup)
      ReadingHtmlDocument = MessageHtml.Document(inlined, allowRemote);
    else if (keepKind && MailBodyKind.IsHtml(ReadingBodyKind))
      ReadingHtmlDocument = MessageHtml.Document(MessageHtml.FromPlain(text), allowRemote);
    else
      ReadingHtmlDocument = "";
    ReadingBody = text ?? "";
    ReadingSource = body.RawEml.Length == 0
      ? ""
      : System.Text.Encoding.UTF8.GetString(body.RawEml);
    ReadingEnvelope = body.Envelope.Line;
    HasReadingEnvelope = !string.IsNullOrWhiteSpace(ReadingEnvelope);
    ReadingFiles.Clear();
    foreach (var file in files) {
      if (IsInlineImage(file, html ?? ""))
        continue;
      ReadingFiles.Add(file);
    }
    HasReadingFiles = ReadingFiles.Count > 0;
    HasReading = true;
    var fattura = FatturaPaDocument.FromAttachments(files);
    ReadingFattura = fattura?.Text ?? "";
    HasReadingFattura = fattura is not null;
    if (!keepKind)
      ApplyBodyKind(fattura is not null && UseFatturaPa
        ? MailBodyKind.Fattura
        : MailBodyKind.DefaultView(html, inner ? body.InnerText : body.Text, _bodyPreference));
    NotifyRemoteContent();
  }

  private static bool IsInlineImage(MailFileAttachment file, string html) {
    if (string.IsNullOrWhiteSpace(file.ContentId))
      return false;
    if (!file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
      return false;
    return html.Contains("cid:" + file.ContentId, StringComparison.OrdinalIgnoreCase);
  }

  private void ClearReading() {
    _reading = null;
    _pendingWindow = null;
    HasReading = false;
    HasReadingCc = false;
    ReadingSubject = "";
    ReadingFrom = "";
    ReadingTo = "";
    ReadingCc = "";
    ReadingDate = "";
    ReadingBody = "";
    ReadingHtmlDocument = "";
    ReadingSource = "";
    ReadingEnvelope = "";
    HasReadingEnvelope = false;
    HasReadingFiles = false;
    HasReadingFattura = false;
    ReadingFattura = "";
    ReadingFiles.Clear();
    _allowRemoteForMessage = false;
    _readingHasRemoteContent = false;
    NotifyRemoteContent();
  }

  private void MarkRowAttachments(MailMessageHeader header) {
    if (!header.HasAttachments)
      return;
    foreach (var row in Messages) {
      if (row.Header.Id != header.Id)
        continue;
      if (!row.Header.Folder.Equals(header.Folder, StringComparison.OrdinalIgnoreCase))
        continue;
      row.Header.HasAttachments = true;
      row.RefreshMarks();
    }
  }

  private void StoreArchivedBody(string mailboxId, MailMessageHeader header, MailMessageBody body) {
    if (body.RawEml.Length == 0)
      return;
    if (body.Header.HasAttachments)
      header.HasAttachments = true;
    try {
      var box = Mailboxes.FirstOrDefault(m => m.Id.Equals(mailboxId, StringComparison.OrdinalIgnoreCase));
      var path = box is not null
        ? MailArchiveLayout.EmlPath(box, Mailboxes, header.Folder, header.Id)
        : ArchiveFiles.EmlPath(mailboxId, header.Folder, header.Id);
      File.WriteAllBytes(path, body.RawEml);
      _archive.UpsertBody(
        mailboxId,
        MailArchiveMap.FromHeader(header),
        path,
        MailArchiveMap.BodyText(body, UnwrapEnvelope),
        MailArchiveMap.AttachmentIndex(body, UnwrapEnvelope));
      if (IsInitialSyncComplete(mailboxId))
        _semantic.Wake();
    }
    catch {
    }
  }

  private void PaintSpam(IEnumerable<MessageRowViewModel> rows) {
    foreach (var box in rows.GroupBy(row => row.MailboxId)) {
      foreach (var folder in box.GroupBy(row => row.Header.Folder)) {
        var flags = _archive.SpamFlags(box.Key, folder.Key, EmbeddingModelSpec.Id);
        var junk = MailFolderRole.Kind(null, folder.Key) == "junk";
        foreach (var row in folder) {
          flags.TryGetValue(row.Header.Id, out var flag);
          row.SetSpam(flag.Explicit, !junk && !flag.Explicit && flag.Score >= SpamScore.ShowAt);
        }
      }
    }
  }

  private string? JunkFolder(MailboxAccount box) =>
    FoldersFor(box).FirstOrDefault(folder => MailFolderRole.Kind(folder.Name, folder.FullName) == "junk")?.FullName;

  private void BindArchive(string mailboxId, string folder, IReadOnlyList<MailArchiveHeader> rows) {
    if (Messages.Count > 0
        && (Messages[0].MailboxId != mailboxId
            || !Messages[0].Header.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase))) {
      Messages.Clear();
      if (SelectedMessage is not null
          && !IsVisibleSelection(SelectedMessage)
          && (!SelectedMessage.MailboxId.Equals(mailboxId, StringComparison.OrdinalIgnoreCase)
              || !SelectedMessage.Header.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase))) {
        SelectedMessage = null;
        ClearReading();
      }
    }

    var incoming = new List<MessageRowViewModel>(rows.Count);
    foreach (var row in rows) {
      var header = MailArchiveMap.ToHeader(row);
      ReconcileHeader(header, folder);
      incoming.Add(new MessageRowViewModel { MailboxId = mailboxId, Header = header });
    }

    MailMessageList.Merge(
      Messages,
      incoming,
      row => row.Header.Id,
      (dest, src) => dest.ApplyHeader(src.Header));
    PaintSpam(Messages);
    if (SelectedMessage is { } selected && !IsVisibleSelection(selected)) {
      SelectedMessage = null;
      ClearReading();
    }

    if (TracksCertifiedReceipts(mailboxId) && MailFolderRole.Kind(null, folder) == "sent")
      OverlaySentMarks();
    ApplyOpenedFolderCounts();
    RebuildVisible();
  }

  private void NoticeNewMail(IReadOnlyList<MailMessageHeader> newcomers) {
    if (newcomers.Count == 0)
      return;
    RaiseNotice(newcomers.Where(h => h.EnvelopeKind == EnvelopeKind.PecTransport).ToList(), "PEC arrived");
    RaiseNotice(newcomers.Where(h => h.EnvelopeKind == EnvelopeKind.PecReceipt).ToList(), "Ricevuta arrived");
    RaiseNotice(newcomers.Where(h => h.EnvelopeKind == EnvelopeKind.EidasRem).ToList(), "REM arrived");
  }

  private void RaiseNotice(IReadOnlyList<MailMessageHeader> rows, string title) {
    if (rows.Count == 0)
      return;
    var body = rows.Count == 1 ? rows[0].Subject : rows.Count + " new messages";
    NoticeRequested?.Invoke(title, body);
  }

  private void StopBackfill() {
    _indexMailboxes.Clear();
    _catalogDone.Clear();
    _catalogFolders.Clear();
    _rulesDone.Clear();
    _rulesOffset.Clear();
    _indexSkip.Clear();
    StopPipeline();
    _indexHold.ClearNow();
  }

  private void EnsureIndexing(string mailboxId) {
    if (!string.IsNullOrWhiteSpace(mailboxId))
      _indexMailboxes.Add(mailboxId);
    TrackConnectedMailboxes();
    StartPipeline();
  }

  private void EnsureBodyBackfill(string mailboxId) {
    if (string.IsNullOrWhiteSpace(mailboxId))
      return;
    EnsureIndexing(mailboxId);
  }

  private void StopIndexingMailbox(string mailboxId) {
    _indexMailboxes.Remove(mailboxId);
    _catalogDone.Remove(mailboxId);
    _catalogFolders.RemoveWhere(key =>
      key.StartsWith(mailboxId + "\n", StringComparison.OrdinalIgnoreCase));
    _rulesDone.RemoveWhere(key =>
      key.StartsWith(mailboxId + "\n", StringComparison.OrdinalIgnoreCase));
    foreach (var key in _rulesOffset.Keys.Where(key =>
               key.StartsWith(mailboxId + "\n", StringComparison.OrdinalIgnoreCase)).ToList())
      _rulesOffset.Remove(key);
    DropPipelineMailbox(mailboxId);
  }

  private async Task<bool> ApplyNextArchiveRulesAsync(
    IReadOnlyList<IndexMailboxSnap> snapshot,
    CancellationToken token) {
    foreach (var box in snapshot) {
      if (box.Session is not { IsConnected: true, SupportsFolders: true })
        continue;
      var account = MailboxById(box.Id);
      if (account is null)
        continue;
      var names = box.Folders.Select(folder => (folder.Name, folder.FullName)).ToList();
      foreach (var folder in box.Folders) {
        var key = CatalogKey(box.Id, folder.FullName);
        if (_rulesDone.Contains(key))
          continue;
        await WaitIfIndexingPausedAsync(token).ConfigureAwait(false);
        var headers = _archive.ListFolder(box.Id, folder.FullName).Select(MailArchiveMap.ToHeader).ToList();
        _rulesOffset.TryGetValue(key, out var offset);
        if (offset > headers.Count)
          offset = 0;
        var slice = headers.Skip(offset).Take(MailPipeline.RulesBatch).ToList();
        if (slice.Count > 0)
          await ApplyRulesToFolderAsync(account, box.Session, folder.FullName, slice, names, token)
            .ConfigureAwait(false);
        if (offset + slice.Count >= headers.Count) {
          _rulesDone.Add(key);
          _rulesOffset.Remove(key);
        }
        else
          _rulesOffset[key] = offset + slice.Count;
        return true;
      }
    }

    return false;
  }

  private List<IndexMailboxSnap> CaptureIndexSnapshot() {
    var rows = new List<IndexMailboxSnap>();
    foreach (var id in _indexMailboxes.ToList()) {
      var box = MailboxById(id);
      var session = SyncSessionFor(box);
      var cataloged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (var folder in FoldersFor(box)) {
        if (_catalogFolders.Contains(CatalogKey(id, folder.FullName)))
          cataloged.Add(folder.FullName);
      }

      rows.Add(new IndexMailboxSnap(
        id,
        session,
        FoldersFor(box).Select(f => (f.FullName, f.Name)).ToList(),
        SelectedMailbox?.Id == id ? SelectedFolder?.FullName : null,
        _catalogDone.Contains(id),
        cataloged));
    }

    return rows;
  }

  private readonly record struct IndexMailboxSnap(
    string Id,
    IMailSession? Session,
    IReadOnlyList<(string FullName, string Name)> Folders,
    string? OpenFolder,
    bool CatalogDone,
    IReadOnlySet<string> CatalogedFolders);

  private async Task SetIndexLineAsync(string line, CancellationToken token) =>
    await UiAsync(() => {
      if (!token.IsCancellationRequested)
        _indexHold.Set(line);
    }).ConfigureAwait(false);

  private void TrackConnectedMailboxes() {
    foreach (var box in Mailboxes) {
      // Client pipeline indexes local stores only; Api sync owns remote mailboxes.
      if (!box.IsLocalStore)
        continue;
      if (SessionFor(box) is { IsConnected: true })
        _indexMailboxes.Add(box.Id);
    }
  }

  private List<string> ReadyMailboxIds() {
    var ids = new List<string>();
    foreach (var box in Mailboxes) {
      if (IsInitialSyncComplete(box.Id))
        ids.Add(box.Id);
    }

    return ids;
  }

  private string GlobalIndexLine() {
    var total = _archive.TotalMessageCount();
    var missing = _archive.MissingBodyCount();
    var skip = Math.Min(_indexSkip.Count, Math.Max(0, missing));
    return MailIndexProgress.Line(Math.Max(0, total - missing + skip), total);
  }

  private List<MailArchiveUid> NextMissingBodies(IReadOnlyCollection<string> readyIds) {
    if (readyIds.Count == 0)
      return [];
    var rows = new List<MailArchiveUid>();
    foreach (var item in _archive.MissingBodies(readyIds, IndexBodyLookahead)) {
      var key = MailMessageKey.Of(item.MailboxId, item.Folder, item.Uid);
      if (_indexSkip.Contains(key))
        continue;
      if (item.Size > MailFetch.MaxBackfillBytes) {
        _indexSkip.Add(key);
        continue;
      }

      rows.Add(item);
      if (rows.Count >= IndexBodyChunk)
        break;
    }

    return rows;
  }

  private MailboxAccount? MailboxById(string mailboxId) =>
    Mailboxes.FirstOrDefault(m => m.Id.Equals(mailboxId, StringComparison.OrdinalIgnoreCase))
    ?? _files.Current.FindMailbox(mailboxId);

  private void RefreshIndexedFolderCounts(string mailboxId, string folder, (int Total, int Unread) counts) {
    var view = FoldersFor(MailboxById(mailboxId))
      .FirstOrDefault(f => f.FullName.Equals(folder, StringComparison.OrdinalIgnoreCase));
    if (view is null)
      return;
    view.Total = counts.Total;
    view.Unread = counts.Unread;
    NotifyFolderCounts();
  }

  private async Task DisconnectMailboxAsync(string mailboxId) {
    StopIndexingMailbox(mailboxId);
    foreach (var session in TakeSessions(mailboxId))
      await session.DisposeAsync();
    _foldersByMailbox.Remove(mailboxId);
    _quotaByMailbox.Remove(mailboxId);
    if (SelectedMailbox?.Id == mailboxId) {
      Messages.Clear();
      RebuildVisible();
      ClearReading();
      Folders.Clear();
      FolderStats = "";
    }

    RebuildFolderTree();
  }

  private void NotifyMessageCommands() {
    StartComposeCommand.NotifyCanExecuteChanged();
    GetMessagesCommand.NotifyCanExecuteChanged();
    ReplyCommand.NotifyCanExecuteChanged();
    ReplyAllCommand.NotifyCanExecuteChanged();
    ForwardCommand.NotifyCanExecuteChanged();
    MoveToFolderCommand.NotifyCanExecuteChanged();
    MarkSpamCommand.NotifyCanExecuteChanged();
    MarkNotSpamCommand.NotifyCanExecuteChanged();
    MarkReadCommand.NotifyCanExecuteChanged();
    MarkUnreadCommand.NotifyCanExecuteChanged();
    ToggleFlagCommand.NotifyCanExecuteChanged();
    SetPriorityCommand.NotifyCanExecuteChanged();
    DeleteMessagesCommand.NotifyCanExecuteChanged();
    OpenMessageWindowCommand.NotifyCanExecuteChanged();
    PrintMessageCommand.NotifyCanExecuteChanged();
    SaveMessagePdfCommand.NotifyCanExecuteChanged();
    SaveAttachmentsZipCommand.NotifyCanExecuteChanged();
    NotifyFolderCommands();
  }

  private void NotifyFolderCommands() {
    CreateFolderCommand.NotifyCanExecuteChanged();
    EmptyFolderCommand.NotifyCanExecuteChanged();
    MarkFolderReadCommand.NotifyCanExecuteChanged();
    MarkFolderUnreadCommand.NotifyCanExecuteChanged();
    DeleteCustomFolderCommand.NotifyCanExecuteChanged();
    DetachPstCommand.NotifyCanExecuteChanged();
    NotifyLocalArchiveCommands();
    OnPropertyChanged(nameof(ShowFolderContext));
    OnPropertyChanged(nameof(ShowNewFolder));
    OnPropertyChanged(nameof(ShowDetachPst));
    OnPropertyChanged(nameof(EmptyFolderLabel));
  }

  private void NotifyLocalArchiveCommands() {
    ImportEmlCommand.NotifyCanExecuteChanged();
    ImportThunderbirdCommand.NotifyCanExecuteChanged();
    MoveStoreCommand.NotifyCanExecuteChanged();
    ExportArchiveCommand.NotifyCanExecuteChanged();
  }

  partial void OnHasReadingFilesChanged(bool value) =>
    SaveAttachmentsZipCommand.NotifyCanExecuteChanged();

  private IReadOnlyList<MessageRowViewModel> TargetRows() {
    var keys = _selectedKeys.Count > 0
      ? _selectedKeys
      : SelectedMessage is { } one ? [one.Key] : [];
    return MailMessageList.Resolve(keys, VisibleMessages.Concat(Messages), row => row.Key);
  }

  private bool IsVisibleSelection(MessageRowViewModel row) {
    if (MessageFilter.Trim().Length > 0)
      return VisibleMessages.Any(item => item.Key == row.Key);
    return Messages.Any(item => item.Key == row.Key);
  }

  private IReadOnlyList<FolderNodeViewModel> TargetFolderNodes() {
    if (SelectedFolderNodes.Count > 0)
      return SelectedFolderNodes.Where(node => node is { IsAccount: false, Folder: not null }).ToList();
    return SelectedFolderNode is { IsAccount: false, Folder: not null } node ? [node] : [];
  }

  private IReadOnlyList<(MailboxAccount Box, FolderRowViewModel Folder)> TargetCustomFolderRoots() {
    var picks = new List<(MailboxAccount Box, FolderRowViewModel Folder)>();
    foreach (var node in TargetFolderNodes()) {
      if (node.Mailbox is not { } box || node.Folder is not { } folder)
        continue;
      if (!MailFolderRole.IsCustom(folder.Name, folder.FullName))
        continue;
      picks.Add((box, folder));
    }

    var roots = MailSelection.Roots(picks.Select(pick => (pick.Box.Id, pick.Folder.FullName)));
    return picks
      .Where(pick => roots.Any(root =>
        root.MailboxId.Equals(pick.Box.Id, StringComparison.OrdinalIgnoreCase)
        && root.Folder.Equals(pick.Folder.FullName, StringComparison.OrdinalIgnoreCase)))
      .ToList();
  }

  private IReadOnlyList<uint> TargetIds(IReadOnlyList<MessageRowViewModel>? rows = null) =>
    (rows ?? TargetRows()).Select(r => r.Header.Id).ToList();

  private async Task MoveRowsAsync(
    IReadOnlyList<MessageRowViewModel> rows,
    string destFolder,
    string? destMailboxId = null) {
    if (rows.Count == 0)
      return;
    foreach (var group in rows.GroupBy(row => MailMessageKey.Of(row.MailboxId, row.Header.Folder, 0))) {
      var groupRows = group.ToList();
      await MoveIdsAsync(
        TargetIds(groupRows),
        destFolder,
        fromFolder: group.Key.Folder,
        rows: groupRows,
        destMailboxId: destMailboxId,
        sourceMailboxId: group.Key.MailboxId);
    }
  }

  private async Task MoveIdsAsync(
    IReadOnlyList<uint> ids,
    string destFolder,
    string? fromFolder = null,
    IReadOnlyList<MessageRowViewModel>? rows = null,
    string? destMailboxId = null,
    string? sourceMailboxId = null) {
    var sourceBox = MailboxById(sourceMailboxId ?? SelectedMailbox?.Id ?? "")
      ?? SelectedMailbox;
    var destBox = MailboxById(destMailboxId ?? sourceBox?.Id ?? "")
      ?? sourceBox;
    if (sourceBox is null || destBox is null || ids.Count == 0)
      return;
    var source = fromFolder ?? SelectedFolder?.FullName;
    if (string.IsNullOrWhiteSpace(source))
      return;
    // Snapshot before awaits - drop may highlight another tree node.
    var viewMailboxId = SelectedMailbox?.Id;
    var viewFolder = SelectedFolder?.FullName;
    var viewAll = IsAllEmailsFolder(SelectedFolder);
    await RunMailMutationAsync(Copy.Moving, async token => {
      var sourceSession = await EnsureMailboxReadyAsync(sourceBox, token);
      var destSession = destBox.Id.Equals(sourceBox.Id, StringComparison.OrdinalIgnoreCase)
        ? sourceSession
        : await EnsureMailboxReadyAsync(destBox, token);
      var dest = destFolder;
      if (string.IsNullOrWhiteSpace(dest))
        dest = InboxOf(destBox)?.FullName ?? "";
      if (string.IsNullOrWhiteSpace(dest)
          || destSession is not { IsConnected: true, SupportsFolders: true }) {
        await UiAsync(() => Status = Copy.CannotMoveSystemFolder).ConfigureAwait(false);
        return;
      }

      if (sourceBox.Id.Equals(destBox.Id, StringComparison.OrdinalIgnoreCase)
          && source.Equals(dest, StringComparison.OrdinalIgnoreCase)) {
        await UiAsync(() => Status = Copy.AlreadyInFolder).ConfigureAwait(false);
        return;
      }

      if (sourceBox.Id.Equals(destBox.Id, StringComparison.OrdinalIgnoreCase)) {
        if (sourceSession is not { IsConnected: true, SupportsFolders: true }) {
          await UiAsync(() => Status = Copy.CannotMoveSystemFolder).ConfigureAwait(false);
          return;
        }

        NoteUiMailChange();
        var result = await sourceSession.MoveMessagesAsync(source, ids, dest, token);
        if (!result.IsSuccess) {
          await UiAsync(() => Status = string.Join(" ", result.Messages)).ConfigureAwait(false);
          return;
        }

        // Keep archive rows (and spam marks / embeddings) under the destination folder.
        _archive.RelocateUids(sourceBox.Id, source, dest, ids.ToList());
        await UiAsync(() => {
          ApplyFolderMoveCounts(sourceBox, destBox, source, dest, ids.Count, rows);
          RemoveDroppedRows(sourceBox.Id, source, ids);
          Status = string.Format(Copy.MovedMessages, ids.Count);
        }).ConfigureAwait(false);
        await RefreshViewAfterMoveAsync(
          viewMailboxId,
          viewFolder,
          viewAll,
          sourceBox,
          source,
          destBox,
          dest,
          token).ConfigureAwait(false);
        return;
      }

      if (sourceSession is null) {
        await UiAsync(() => Status = Copy.CannotMoveSystemFolder).ConfigureAwait(false);
        return;
      }

      NoteUiMailChange();
      var copied = new List<uint>();
      foreach (var id in ids) {
        if (!await CopyUidToMailboxAsync(sourceBox, sourceSession, destBox, source, dest, id, token))
          continue;
        await RemoveCopiedUidsAsync(sourceBox, sourceSession, source, [id], token);
        copied.Add(id);
      }

      if (copied.Count == 0) {
        await UiAsync(() => Status = string.Format(Copy.MovedMessages, 0)).ConfigureAwait(false);
        return;
      }

      await UiAsync(() => {
        ApplyFolderMoveCounts(sourceBox, destBox, source, dest, copied.Count, rows);
        RemoveDroppedRows(sourceBox.Id, source, copied);
        Status = string.Format(Copy.MovedMessages, copied.Count);
      }).ConfigureAwait(false);
      await LoadFoldersAsync(destBox, destSession, token);
      await RefreshViewAfterMoveAsync(
        viewMailboxId,
        viewFolder,
        viewAll,
        sourceBox,
        source,
        destBox,
        dest,
        token).ConfigureAwait(false);
    });
  }

  private async Task RefreshViewAfterMoveAsync(
    string? viewMailboxId,
    string? viewFolder,
    bool viewAll,
    MailboxAccount sourceBox,
    string sourceFolder,
    MailboxAccount destBox,
    string destFolder,
    CancellationToken token) {
    if (viewAll) {
      await ShowAllEmailsArchiveAsync(token).ConfigureAwait(false);
      return;
    }

    if (string.IsNullOrWhiteSpace(viewMailboxId) || string.IsNullOrWhiteSpace(viewFolder))
      return;

    var openAffected =
      (viewMailboxId.Equals(sourceBox.Id, StringComparison.OrdinalIgnoreCase)
        && viewFolder.Equals(sourceFolder, StringComparison.OrdinalIgnoreCase))
      || (viewMailboxId.Equals(destBox.Id, StringComparison.OrdinalIgnoreCase)
        && viewFolder.Equals(destFolder, StringComparison.OrdinalIgnoreCase));
    if (!openAffected)
      return;

    // OpenFolderSession owns list paint; mutation success only asks for a reload.
    await UiAsync(ReloadOpenFolderViaWorkspace).ConfigureAwait(false);
  }

  private async Task<IMailSession?> EnsureMailboxReadyAsync(MailboxAccount box, CancellationToken token) {
    await ConnectMailboxCoreAsync(box, PasswordFor(box), token);
    var session = SessionFor(box);
    if (session is not { IsConnected: true })
      return session;
    if (FoldersFor(box).Count == 0)
      await LoadFoldersAsync(box, session, token);
    return session;
  }

  private async Task<List<uint>> FolderUidsAsync(
    MailboxAccount box,
    IMailSession session,
    string folder,
    CancellationToken token) {
    var ids = new HashSet<uint>(_archive.Uids(box.Id, folder));
    var listed = await session.ListMessagesAsync(folder, ids.Count == 0 ? null : ids, token);
    if (listed.IsSuccess && listed.Value?.Present is { } present) {
      foreach (var id in present)
        ids.Add(id);
    }

    return ids.ToList();
  }

  private IReadOnlyList<FolderRowViewModel> FolderSlice(MailboxAccount box, string root) =>
    FoldersFor(box)
      .Where(folder => MailFolderPath.IsSelfOrUnder(folder.FullName, root))
      .OrderBy(folder => folder.FullName.Length)
      .ThenBy(folder => folder.FullName, StringComparer.OrdinalIgnoreCase)
      .ToList();

  private IEnumerable<string> SiblingNames(MailboxAccount box, string? destParent, string? exceptFolder) {
    foreach (var folder in FoldersFor(box)) {
      if (exceptFolder is not null
          && folder.FullName.Equals(exceptFolder, StringComparison.OrdinalIgnoreCase))
        continue;
      if (MailFolderPath.SameParent(folder.FullName, destParent))
        yield return folder.Name;
    }
  }

  private string? FindMovedFolder(MailboxAccount box, string? destParent, string leaf) =>
    FoldersFor(box).FirstOrDefault(folder =>
      MailFolderPath.Leaf(folder.FullName).Equals(leaf, StringComparison.OrdinalIgnoreCase)
      && MailFolderPath.SameParent(folder.FullName, destParent))?.FullName;

  private void RememberMovedFolder(string sourceMailboxId, string from, string to, string? destMailboxId) {
    _archive.RewriteFolderPrefix(sourceMailboxId, from, to);
    if (MailRuleEngine.RetargetFolders(ActiveRules(), sourceMailboxId, from, to, destMailboxId) > 0)
      _files.Save(_files.Current);
  }

  private async Task SelectAfterFolderMoveAsync(
    MailboxAccount source,
    string from,
    string to,
    string? openFolder,
    CancellationToken token,
    MailboxAccount? destBox = null) {
    _ = token;
    if (SelectedMailbox?.Id != source.Id)
      return;
    if (string.IsNullOrWhiteSpace(openFolder) || !MailFolderPath.IsSelfOrUnder(openFolder, from))
      return;
    FolderRowViewModel? next = null;
    if (destBox is null || destBox.Id.Equals(source.Id, StringComparison.OrdinalIgnoreCase)) {
      var path = MailFolderPath.Rewrite(openFolder, from, to);
      next = FoldersFor(source).FirstOrDefault(f =>
        path is not null && f.FullName.Equals(path, StringComparison.OrdinalIgnoreCase))
        ?? FoldersFor(source).FirstOrDefault(f =>
          f.FullName.Equals(to, StringComparison.OrdinalIgnoreCase));
    }

    var pick = next ?? InboxOf(source) ?? FoldersFor(source).FirstOrDefault();
    await UiAsync(() => SelectedFolder = pick).ConfigureAwait(false);
  }

  private async Task RemoveCopiedUidsAsync(
    MailboxAccount source,
    IMailSession? session,
    string sourceFolder,
    IReadOnlyList<uint> ids,
    CancellationToken token) {
    if (ids.Count == 0)
      return;
    if (session is { IsConnected: true, SupportsFolders: true }) {
      var trash = MailRetention.ResolveTrash(
        FoldersFor(source).Select(f => (f.Name, f.FullName)).ToList());
      if (!string.IsNullOrWhiteSpace(trash)
          && !trash.Equals(sourceFolder, StringComparison.OrdinalIgnoreCase))
        await session.MoveMessagesAsync(sourceFolder, ids, trash, token);
      else
        await session.SetMessageFlagsAsync(sourceFolder, ids, new MailFlagUpdate { Deleted = true }, token);
    }

    DropArchived(source.Id, sourceFolder, ids.ToList());
  }

  private void RemoveDroppedRows(string mailboxId, string folder, IReadOnlyList<uint> ids) {
    var keys = ids.Select(id => MailMessageKey.Of(mailboxId, folder, id));
    var rows = MailMessageList.Resolve(keys, VisibleMessages.Concat(Messages), row => row.Key);
    if (rows.Count == 0) {
      var idSet = ids.ToHashSet();
      rows = VisibleMessages
        .Concat(Messages)
        .Where(row =>
          idSet.Contains(row.Header.Id)
          && row.MailboxId.Equals(mailboxId, StringComparison.OrdinalIgnoreCase)
          && (string.IsNullOrWhiteSpace(folder)
              || row.Header.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase)))
        .GroupBy(row => row.Key)
        .Select(group => group.First())
        .ToList();
    }

    if (rows.Count > 0)
      RemoveRows(rows);
  }

  private async Task<bool> ApplyFlagsAsync(
    MailFlagUpdate update,
    Action<MessageRowViewModel>? apply,
    IReadOnlyList<MessageRowViewModel>? rows = null) {
    var targets = rows ?? TargetRows();
    if (targets.Count == 0)
      return false;
    var ok = true;
    Status = Copy.UpdatingFlags;
    foreach (var group in targets.GroupBy(row => MailMessageKey.Of(row.MailboxId, row.Header.Folder, 0))) {
      var box = MailboxById(group.Key.MailboxId) ?? SelectedMailbox;
      var session = SessionFor(box);
      var folder = group.Key.Folder;
      var groupRows = group.ToList();
      var previous = groupRows
        .Select(row => (row, row.Header.IsSeen, row.Header.IsFlagged, row.Header.Priority))
        .ToList();
      var remote = session is { SupportsFolders: true };
      var pending = box is not null && UsesImap(box) && !update.Deleted;
      if (!remote && box is null) {
        Status = Copy.Connecting;
        ok = false;
        continue;
      }

      NoteUiMailChange();
      if (update.Seen is { } seen && SelectedFolder is { } current
          && current.FullName.Equals(folder, StringComparison.OrdinalIgnoreCase))
        ApplyUnreadDelta(current, groupRows, seen);
      if (apply is not null) {
        foreach (var row in groupRows) {
          apply(row);
          row.RefreshMarks();
        }
      }

      if (box is not null && apply is not null)
        _archive.SetLocalFlags(
          box.Id,
          folder,
          groupRows.Select(r => (r.Header.Id, r.Header.IsSeen, r.Header.IsFlagged)),
          pending);
      NotifyFolderCounts();
      RefreshFolderStats();
      if (!remote || session is null) {
        if (apply is not null)
          continue;
        Status = Copy.Connecting;
        ok = false;
        continue;
      }

      Result result;
      try {
        result = await session.SetMessageFlagsAsync(
          folder,
          TargetIds(groupRows),
          update,
          CancellationToken.None).ConfigureAwait(true);
      }
      catch (OperationCanceledException) {
        continue;
      }

      if (result.IsSuccess) {
        if (box is not null && pending)
          _archive.ClearPendingFlags(box.Id, folder, TargetIds(groupRows));
        continue;
      }

      if (IsSoftFlagFailure(result) || update.Deleted) {
        if (!result.IsSuccess && update.Deleted)
          ok = false;
        continue;
      }

      foreach (var item in previous) {
        item.row.Header.IsSeen = item.IsSeen;
        item.row.Header.IsFlagged = item.IsFlagged;
        item.row.Header.Priority = item.Priority;
        item.row.RefreshMarks();
      }

      if (box is not null && apply is not null)
        _archive.SetLocalFlags(
          box.Id,
          folder,
          previous.Select(item => (item.row.Header.Id, item.IsSeen, item.IsFlagged)),
          pending: false);
      if (SelectedFolder is { } open
          && open.FullName.Equals(folder, StringComparison.OrdinalIgnoreCase))
        ApplyOpenedFolderCounts();
      NotifyFolderCounts();
      RefreshFolderStats();
      Status = string.Join(" ", result.Messages);
      ok = false;
    }

    if (ok)
      Status = "Updated.";
    return ok;
  }

  private void RemoveRows(IReadOnlyList<MessageRowViewModel> rows) {
    ApplyRemovedCounts(rows);
    var drop = rows.Select(row => row.Key).ToHashSet();
    for (var i = Messages.Count - 1; i >= 0; i--) {
      if (drop.Contains(Messages[i].Key))
        Messages.RemoveAt(i);
    }

    for (var i = VisibleMessages.Count - 1; i >= 0; i--) {
      if (drop.Contains(VisibleMessages[i].Key))
        VisibleMessages.RemoveAt(i);
    }

    SelectedMessages.Clear();
    _selectedKeys.Clear();
    SelectedMessage = null;
    NotifyMessageCommands();
    RestoreMessageGridSelection();
    RefreshFolderStats();
  }

  private void ApplyOpenedFolderCounts(bool confirmEmpty = false) {
    if (SelectedFolder is null)
      return;

    // All Emails is a synthetic list; painted rows are the authority.
    if (IsAllEmailsFolder(SelectedFolder)) {
      SelectedFolder.Total = Messages.Count;
      SelectedFolder.Unread = Messages.Count(m => !m.Header.IsSeen);
      NotifyFolderCounts();
      return;
    }

    var archiveTotal = 0;
    var archiveUnread = 0;
    if (SelectedMailbox is not null
        && !string.IsNullOrWhiteSpace(SelectedFolder.FullName)) {
      var counts = _archive.FolderCounts(SelectedMailbox.Id, SelectedFolder.FullName);
      archiveTotal = counts.Total;
      archiveUnread = counts.Unread;
    }

    var paintedUnread = Messages.Count(m => !m.Header.IsSeen);
    if (!MailFolderStats.TryResolveOpenedCounts(
          archiveTotal,
          archiveUnread,
          Messages.Count,
          paintedUnread,
          confirmEmpty,
          out var total,
          out var unread)) {
      // Mid-open empty paint: keep IMAP STATUS until open/sync finishes.
      return;
    }

    if (confirmEmpty
        && total == 0
        && unread == 0
        && SelectedMailbox is not null
        && !string.IsNullOrWhiteSpace(SelectedFolder.FullName))
      _catalogFolders.Add(CatalogKey(SelectedMailbox.Id, SelectedFolder.FullName));

    SelectedFolder.Total = total;
    SelectedFolder.Unread = unread;
    NotifyFolderCounts();
  }

  private void ApplyUnreadDelta(FolderRowViewModel folder, IReadOnlyList<MessageRowViewModel> rows, bool seen) {
    var change = seen
      ? rows.Count(r => !r.Header.IsSeen)
      : rows.Count(r => r.Header.IsSeen);
    folder.Unread = Math.Max(0, folder.Unread + (seen ? -change : change));
  }

  private void ApplyRemovedCounts(IReadOnlyList<MessageRowViewModel> rows) {
    if (SelectedFolder is not { } folder)
      return;
    folder.Total = Math.Max(0, folder.Total - rows.Count);
    folder.Unread = Math.Max(0, folder.Unread - rows.Count(r => !r.Header.IsSeen));
    NotifyFolderCounts();
  }

  private void ApplyFolderMoveCounts(
    MailboxAccount sourceBox,
    MailboxAccount destBox,
    string source,
    string destFolder,
    int count,
    IReadOnlyList<MessageRowViewModel>? rows) {
    var unread = rows?.Count(r => !r.Header.IsSeen) ?? 0;
    var from = FolderRow(sourceBox, source);
    var dest = FolderRow(destBox, destFolder);
    if (from is not null) {
      from.Total = Math.Max(0, from.Total - count);
      from.Unread = Math.Max(0, from.Unread - unread);
    }

    if (dest is not null) {
      dest.Total += count;
      dest.Unread += unread;
    }

    NotifyFolderCounts();
  }

  private FolderRowViewModel? FolderRow(MailboxAccount? box, string fullName) =>
    FoldersFor(box).FirstOrDefault(f =>
      f.FullName.Equals(fullName, StringComparison.OrdinalIgnoreCase));

  private void NotifyFolderCounts() {
    foreach (var account in FolderTree)
      ApplyRetentionBadge(account);
    RefreshAllEmailsCounts();
  }

  public void RefreshRetentionBadges() =>
    NotifyFolderCounts();

  private void ApplyRetentionBadge(FolderNodeViewModel node) {
    if (node.Mailbox is { } box && node.Folder is { } folder)
      node.RetentionDays = MailRetention.DaysFor(box.Id, folder.FullName, _files.Current.Retention);
    else
      node.RetentionDays = 0;
    node.NotifyCounts();
    foreach (var child in node.Children)
      ApplyRetentionBadge(child);
  }

  private void RefreshFolderStats() {
    if (SelectedFolder is null) {
      FolderStats = "";
      return;
    }

    FolderStats = MailFolderStats.Line(
      SelectedFolder.Name,
      SelectedFolder.Total,
      SelectedFolder.Unread,
      VisibleMessages.Count);
  }

  private static IReadOnlyList<MailRecipient> Recipients(string? text) =>
    RecipientParser.Parse(text);

  private static List<MailRecipient> DistinctRecipients(IEnumerable<MailRecipient> rows, string self) =>
    rows
      .Where(r => r.IsValid && !r.Address.Equals(self, StringComparison.OrdinalIgnoreCase))
      .DistinctBy(r => r.Address, StringComparer.OrdinalIgnoreCase)
      .ToList();

  private static string JoinRecipients(IEnumerable<MailRecipient> rows) =>
    string.Join(", ", rows.Select(r => r.Tooltip));

  private void KickFolderLoad(string folder) {
    if (_screenshotSample)
      return;
    if (!Dispatcher.UIThread.CheckAccess()) {
      Dispatcher.UIThread.Post(() => KickFolderLoad(folder));
      return;
    }

    CancelAndDrop(ref _folderLoad);
    OpenFolderViaWorkspace(SelectedMailbox, folder);
    // Remote folders paint from archive only; wake Api sync so STATUS-unread
    // folders that are still empty locally get fetched without a restart.
    if (SelectedMailbox is { IsLocalStore: false } && ApiClient() is { } api)
      _ = api.WakeSyncAsync();
  }

  private void KickAllEmailsLoad() {
    if (_screenshotSample)
      return;
    if (!Dispatcher.UIThread.CheckAccess()) {
      Dispatcher.UIThread.Post(KickAllEmailsLoad);
      return;
    }

    ClearOpenFolderSession();
    CancelAndDrop(ref _folderLoad);
    var cts = new CancellationTokenSource();
    _folderLoad = cts;
    Status = Copy.OpeningFolder;
    _ = OpenAllEmailsAsync(cts.Token);
  }

  private async Task OpenAllEmailsAsync(CancellationToken token) {
    try {
      await ShowAllEmailsArchiveAsync(token).ConfigureAwait(false);
      foreach (var box in Mailboxes.ToList()) {
        token.ThrowIfCancellationRequested();
        if (!IsAllEmailsFolder(SelectedFolder))
          return;
        var inbox = InboxOf(box)?.FullName;
        if (string.IsNullOrWhiteSpace(inbox))
          continue;
        var session = SessionFor(box);
        if (session is not { IsConnected: true })
          continue;
        var known = await Task.Run(() => _archive.Uids(box.Id, inbox), token).ConfigureAwait(false);
        var epoch = Volatile.Read(ref _mailEpoch);
        var result = await session.ListMessagesAsync(inbox, known, token, IndexUiChunk).ConfigureAwait(false);
        if (!result.IsSuccess)
          continue;
        token.ThrowIfCancellationRequested();
        var applyFlags = Volatile.Read(ref _mailEpoch) == epoch;
        ApplyFolderSync(box.Id, inbox, result.Value ?? new MailFolderSync(), applyFlags);
        await ShowAllEmailsArchiveAsync(token).ConfigureAwait(false);
      }

      await UiAsync(() => {
        if (IsAllEmailsFolder(SelectedFolder))
          Status = "";
      }).ConfigureAwait(false);
    }
    catch (OperationCanceledException) {
    }
    catch (Exception ex) when (!token.IsCancellationRequested) {
      ReportFolderFailure(ex);
    }
  }

  private async Task ShowAllEmailsArchiveAsync(CancellationToken token) {
    var rows = await Task.Run(CollectAllInboxHeaders, token).ConfigureAwait(false);
    token.ThrowIfCancellationRequested();
    await UiAsync(() => {
      if (!IsAllEmailsFolder(SelectedFolder))
        return;
      BindArchiveAll(rows);
    }).ConfigureAwait(false);
  }

  private List<MailArchiveHeader> CollectAllInboxHeaders() {
    var rows = new List<MailArchiveHeader>();
    foreach (var box in Mailboxes) {
      var inbox = InboxOf(box)?.FullName;
      if (string.IsNullOrWhiteSpace(inbox))
        continue;
      foreach (var header in _archive.ListFolder(box.Id, inbox)) {
        header.MailboxId = box.Id;
        rows.Add(header);
      }
    }

    rows.Sort(static (a, b) => {
      var byDate = b.Date.CompareTo(a.Date);
      return byDate != 0 ? byDate : b.Uid.CompareTo(a.Uid);
    });
    return rows;
  }

  private void BindArchiveAll(IReadOnlyList<MailArchiveHeader> rows) {
    Messages.Clear();
    foreach (var row in rows) {
      var header = MailArchiveMap.ToHeader(row);
      ReconcileHeader(header, row.Folder);
      Messages.Add(new MessageRowViewModel {
        MailboxId = row.MailboxId,
        Header = header
      });
    }

    PaintSpam(Messages);
    if (SelectedMessage is { } selected && !IsVisibleSelection(selected)) {
      SelectedMessage = null;
      ClearReading();
    }

    ApplyOpenedFolderCounts();
    RebuildVisible();
  }

  private static void ReportFolderFailure(Exception ex) =>
    Dispatcher.UIThread.Post(() => ErrorDialog.Report(ex));

  private void PauseIndexing() =>
    Interlocked.Increment(ref _indexPause);

  private void ResumeIndexing() =>
    Interlocked.Decrement(ref _indexPause);

  private async Task WaitIfIndexingPausedAsync(CancellationToken token) {
    while (Volatile.Read(ref _indexPause) > 0) {
      token.ThrowIfCancellationRequested();
      _indexHolding.TrySetResult();
      await Task.Delay(40, token).ConfigureAwait(false);
    }
  }

  private static string CatalogKey(string mailboxId, string folder) =>
    mailboxId + "\n" + folder;

  private bool IsInitialSyncComplete(string mailboxId) {
    var box = MailboxById(mailboxId);
    return box?.InitialSyncCompleted == true || _catalogDone.Contains(mailboxId);
  }

  private void MarkExistingSyncComplete() {
    var changed = false;
    foreach (var box in _files.Current.Mailboxes) {
      if (box.InitialSyncCompleted)
        continue;
      if (_archive.MessageCount(box.Id) <= 0)
        continue;
      box.InitialSyncCompleted = true;
      changed = true;
    }

    foreach (var box in _files.Current.Mailboxes)
      _archive.SetKeywordIndexEnabled(box.Id, box.InitialSyncCompleted);
    if (changed)
      _files.Save(_files.Current);
  }

  private void MarkFolderCataloged(MailboxAccount box, string folder, IMailSession? session) {
    _catalogFolders.Add(CatalogKey(box.Id, folder));
    if (session is not { SupportsFolders: true } || AllFoldersCataloged(box))
      TryCompleteInitialSync(box);
  }

  private bool AllFoldersCataloged(MailboxAccount box) {
    var folders = FoldersFor(box);
    if (folders.Count == 0)
      return false;
    return folders.All(folder => _catalogFolders.Contains(CatalogKey(box.Id, folder.FullName)));
  }

  private void TryCompleteInitialSync(MailboxAccount? box) {
    if (box is null || box.InitialSyncCompleted)
      return;
    if (FoldersFor(box).Count > 0 && !AllFoldersCataloged(box))
      return;
    box.InitialSyncCompleted = true;
    _catalogDone.Add(box.Id);
    var stored = _files.Current.FindMailbox(box.Id);
    if (stored is not null)
      stored.InitialSyncCompleted = true;
    _files.Save(_files.Current);
    _archive.SetKeywordIndexEnabled(box.Id, true);
    _archive.RebuildKeywordIndex(box.Id);
    _semantic.NotifySettingsChanged();
  }

  private async Task UiAsync(Action work) {
    if (Dispatcher.UIThread.CheckAccess())
      work();
    else
      await Dispatcher.UIThread.InvokeAsync(work);

    await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
  }

  private async Task RunAsync(string busy, Func<CancellationToken, Task> work) {
    CancelAndDrop(ref _work);
    var cts = new CancellationTokenSource();
    _work = cts;
    IsBusy = true;
    ConnectCommand.NotifyCanExecuteChanged();
    GetMessagesCommand.NotifyCanExecuteChanged();
    SignInGoogleCommand.NotifyCanExecuteChanged();
    SignInMicrosoftCommand.NotifyCanExecuteChanged();
    NotifyMessageCommands();
    Status = busy;
    try {
      await work(cts.Token);
    }
    catch (OperationCanceledException) {
      Status = Copy.Cancelled;
    }
    finally {
      IsBusy = false;
      ConnectCommand.NotifyCanExecuteChanged();
      GetMessagesCommand.NotifyCanExecuteChanged();
      SignInGoogleCommand.NotifyCanExecuteChanged();
      SignInMicrosoftCommand.NotifyCanExecuteChanged();
      NotifyMessageCommands();
    }
  }
}


public sealed class PromptRequest {
  public required string Title { get; init; }

  public required string Message { get; init; }

  public string Placeholder { get; init; } = "";

  public bool Password { get; init; }

  public bool RepeatPassword { get; init; }

  public string RepeatMessage { get; init; } = "";

  public string RequiredMessage { get; init; } = "";

  public string MismatchMessage { get; init; } = "";

  public bool ConfirmOnly { get; init; }

  public string? ConfirmLabel { get; init; }
}
