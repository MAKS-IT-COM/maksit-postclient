using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;


namespace MaksIT.PostClient.UI.ViewModels;


public sealed partial class SemanticSearchViewModel : ObservableObject {
  private readonly AppConfigurationService _files;
  private readonly ISemanticSearchService _semantic;
  private readonly Func<MailPolicyScope, IReadOnlyList<SpamListItem>>? _examples;
  private readonly Action<SpamListItem>? _deleteExample;
  private readonly Func<SpamListItem, Task>? _notSpamExample;
  private readonly Func<Task<string>>? _runServerPass;
  private int _statusPosted;
  private bool _loadingScope;

  public SemanticSearchViewModel(
    AppConfigurationService files,
    ISemanticSearchService semantic,
    Func<MailPolicyScope, IReadOnlyList<SpamListItem>>? examples = null,
    Action<SpamListItem>? deleteExample = null,
    Func<SpamListItem, Task>? notSpamExample = null,
    Func<Task<string>>? runServerPass = null,
    IReadOnlyList<MailboxAccount>? mailboxes = null) {
    _files = files;
    _semantic = semantic;
    _examples = examples;
    _deleteExample = deleteExample;
    _notSpamExample = notSpamExample;
    _runServerPass = runServerPass;
    Scopes = [
      new ChoiceRow { Id = nameof(MailPolicyScope.Server), Title = ApiPlacementPresentation.ServerScopeTitle(Copy) },
      new ChoiceRow { Id = nameof(MailPolicyScope.Client), Title = Copy.RulesScopeClient }
    ];
    Scope = DefaultScope(mailboxes);
    ApplyScopeSettings();
    status = semantic.StatusLine;
    modelFilesReady = EmbeddingModelSpec.FilesLookReady();
    RefreshStats();
    ReloadExamples();
    semantic.Changed += OnChanged;
  }

  public UiCopy Copy =>
    UiLocale.Copy;

  public IReadOnlyList<ChoiceRow> Scopes { get; }

  public string WindowTitle =>
    Copy.SemanticSearchTitle;

  public ChoiceRow? SelectedScopeRow {
    get => Scopes.FirstOrDefault(s => s.Id.Equals(Scope.ToString(), StringComparison.Ordinal));
    set {
      if (value is null)
        return;
      Scope = value.Id.Equals(nameof(MailPolicyScope.Client), StringComparison.Ordinal)
        ? MailPolicyScope.Client
        : MailPolicyScope.Server;
    }
  }

  public string ApiPlacementTitle =>
    ApiPlacementPresentation.Title(Copy);

  public string ApiPlacementHint =>
    ApiPlacementPresentation.Hint(Copy);

  public bool GpuAvailable =>
    GpuProbe.SupportsBoost;

  /// <summary>
  /// Same-machine UI+Api: client indices never take the GPU (Api preferred).
  /// </summary>
  public bool ClientSharesPcWithApi =>
    IsClientScope && LocalApiHost.IsCoLocated();

  public bool GpuChoiceEnabled =>
    GpuAvailable && !IsWorking && !ClientSharesPcWithApi;

  public string ModelsPath =>
    AppPaths.ModelsDirectory();

  public bool IsClientScope =>
    Scope == MailPolicyScope.Client;

  public bool IsServerScope =>
    Scope == MailPolicyScope.Server;

  public string DeviceHint =>
    ApiPlacementPresentation.IndicesDeviceHint(Copy, Scope);

  public bool ShowApiPlacement =>
    IsServerScope;

  public string DeviceGroupName =>
    IsClientScope ? "semantic-device-client" : "semantic-device-server";

  public string ScopeHint =>
    Scope == MailPolicyScope.Client ? Copy.IndicesHintClient : Copy.IndicesHintServer;

  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsClientScope))]
  [NotifyPropertyChangedFor(nameof(IsServerScope))]
  [NotifyPropertyChangedFor(nameof(ShowApiPlacement))]
  [NotifyPropertyChangedFor(nameof(DeviceHint))]
  [NotifyPropertyChangedFor(nameof(ClientSharesPcWithApi))]
  [NotifyPropertyChangedFor(nameof(GpuChoiceEnabled))]
  [NotifyPropertyChangedFor(nameof(DeviceGroupName))]
  [NotifyPropertyChangedFor(nameof(ScopeHint))]
  [NotifyPropertyChangedFor(nameof(SelectedScopeRow))]
  private MailPolicyScope scope = MailPolicyScope.Client;

  [ObservableProperty]
  private bool enabled;

  [ObservableProperty]
  private bool spamFilter;

  public ObservableCollection<SpamListItem> Examples { get; } = [];

  [ObservableProperty]
  private string device = SemanticDevice.Cpu;

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
  private string status = "";

  [ObservableProperty]
  private string keywordStatus = "";

  [ObservableProperty]
  private string meaningStatus = "";

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
  [NotifyCanExecuteChangedFor(nameof(RebuildKeywordCommand))]
  [NotifyCanExecuteChangedFor(nameof(RebuildMeaningCommand))]
  [NotifyCanExecuteChangedFor(nameof(SanitizeIndicesCommand))]
  private bool isWorking;

  [ObservableProperty]
  [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
  private bool modelFilesReady;

  public bool IsCpu {
    get => SemanticDevice.IsCpu(Device);
    set {
      if (value)
        Device = SemanticDevice.Cpu;
    }
  }

  public bool IsGpu {
    get => SemanticDevice.IsGpu(Device);
    set {
      if (value && !ClientSharesPcWithApi)
        Device = SemanticDevice.Gpu;
    }
  }

  public void Persist() {
    if (_loadingScope)
      return;
    var device = SemanticDevice.Normalize(Device);
    if (IsClientScope && LocalApiHost.IsCoLocated() && SemanticDevice.IsGpu(device))
      device = SemanticDevice.Cpu;
    var settings = new SemanticSearchSettings {
      Enabled = Enabled,
      SpamFilter = SpamFilter,
      Device = device
    };
    settings.Normalize();
    if (Scope == MailPolicyScope.Client) {
      _files.SaveClientSemantic(settings);
      _semantic.NotifySettingsChanged();
    }
    else
      _files.SaveServerSemantic(settings);
  }

  [RelayCommand(CanExecute = nameof(CanDownload))]
  private async Task RetryAsync() {
    if (EmbeddingModelSpec.FilesLookReady()) {
      ModelFilesReady = true;
      return;
    }

    if (IsClientScope) {
      _semantic.NotifySettingsChanged();
      return;
    }

    await RunServerWorkAsync().ConfigureAwait(true);
  }

  [RelayCommand(CanExecute = nameof(CanRepair))]
  private async Task RebuildKeywordAsync() {
    if (IsClientScope)
      await RepairLocalAsync(() => _semantic.RebuildKeywordIndex()).ConfigureAwait(true);
    else
      await RunServerWorkAsync().ConfigureAwait(true);
  }

  [RelayCommand(CanExecute = nameof(CanRepair))]
  private async Task RebuildMeaningAsync() {
    if (IsClientScope)
      await RepairLocalAsync(() => _semantic.RebuildMeaningIndex()).ConfigureAwait(true);
    else
      await RunServerWorkAsync().ConfigureAwait(true);
  }

  [RelayCommand(CanExecute = nameof(CanRepair))]
  private async Task SanitizeIndicesAsync() {
    if (IsClientScope)
      await RepairLocalAsync(() => _semantic.SanitizeIndices()).ConfigureAwait(true);
    else
      await RunServerWorkAsync().ConfigureAwait(true);
  }

  public void Detach() =>
    _semantic.Changed -= OnChanged;

  private bool CanDownload() =>
    !IsWorking
    && !ModelFilesReady
    && !Status.StartsWith("Downloading", StringComparison.OrdinalIgnoreCase)
    && (IsClientScope || _runServerPass is not null);

  private bool CanRepair() =>
    !IsWorking && (IsClientScope || _runServerPass is not null);

  private async Task RepairLocalAsync(Action work) {
    if (!IsClientScope || IsWorking)
      return;
    IsWorking = true;
    try {
      await Task.Run(work).ConfigureAwait(true);
      RefreshStats();
      Status = _semantic.StatusLine;
      ModelFilesReady = EmbeddingModelSpec.FilesLookReady();
    }
    finally {
      IsWorking = false;
    }
  }

  private async Task RunServerWorkAsync() {
    if (_runServerPass is null || IsWorking)
      return;
    IsWorking = true;
    try {
      Status = await _runServerPass().ConfigureAwait(true);
      RefreshStats();
    }
    finally {
      IsWorking = false;
    }
  }

  private void OnChanged() {
    if (Interlocked.Exchange(ref _statusPosted, 1) == 1)
      return;
    Dispatcher.UIThread.Post(ApplyStatus);
  }

  private void ApplyStatus() {
    Interlocked.Exchange(ref _statusPosted, 0);
    if (!IsClientScope)
      return;
    var line = _semantic.StatusLine;
    if (Status != line)
      Status = line;
    ModelFilesReady = EmbeddingModelSpec.FilesLookReady();
    if (line.StartsWith("Downloading", StringComparison.OrdinalIgnoreCase))
      return;
    RefreshStats();
  }

  private void ApplyScopeSettings() {
    var settings = Scope == MailPolicyScope.Client
      ? _files.ClientSemantic()
      : _files.ServerSemantic();
    _loadingScope = true;
    try {
      Enabled = settings.Enabled;
      var device = settings.Device;
      if (IsClientScope && LocalApiHost.IsCoLocated() && SemanticDevice.IsGpu(device))
        device = SemanticDevice.Cpu;
      Device = device;
      SpamFilter = settings.SpamFilter;
    }
    finally {
      _loadingScope = false;
    }
  }

  private void RefreshStats() {
    if (IsClientScope) {
      var stats = _semantic.IndexStats();
      KeywordStatus = string.Format(Copy.IndicesKeywordStats, stats.Messages, stats.KeywordRows);
      MeaningStatus = string.Format(
        Copy.IndicesMeaningStats,
        stats.MeaningRows,
        stats.MeaningPending,
        stats.Orphans);
    }
    else {
      KeywordStatus = Copy.IndicesServerStatsHint;
      MeaningStatus = Copy.IndicesServerStatsHint;
    }

    ReloadExamples();
  }

  partial void OnScopeChanged(MailPolicyScope value) {
    ApplyScopeSettings();
    RefreshStats();
    Status = IsClientScope ? _semantic.StatusLine : "";
    OnPropertyChanged(nameof(IsCpu));
    OnPropertyChanged(nameof(IsGpu));
    RetryCommand.NotifyCanExecuteChanged();
    RebuildKeywordCommand.NotifyCanExecuteChanged();
    RebuildMeaningCommand.NotifyCanExecuteChanged();
    SanitizeIndicesCommand.NotifyCanExecuteChanged();
  }

  partial void OnIsWorkingChanged(bool value) =>
    OnPropertyChanged(nameof(GpuChoiceEnabled));

  partial void OnEnabledChanged(bool value) =>
    Persist();

  partial void OnSpamFilterChanged(bool value) =>
    Persist();

  [RelayCommand]
  private void DeleteExample(SpamListItem? item) {
    if (item is null)
      return;
    _deleteExample?.Invoke(item);
    ReloadExamples();
  }

  [RelayCommand]
  private async Task NotSpamExampleAsync(SpamListItem? item) {
    if (item is null || _notSpamExample is null)
      return;
    await _notSpamExample(item);
    ReloadExamples();
  }

  public void ReloadExamples() {
    Examples.Clear();
    if (_examples is null)
      return;
    foreach (var item in _examples(Scope))
      Examples.Add(item);
  }

  partial void OnDeviceChanged(string value) {
    OnPropertyChanged(nameof(IsCpu));
    OnPropertyChanged(nameof(IsGpu));
    Persist();
  }

  private static MailPolicyScope DefaultScope(IReadOnlyList<MailboxAccount>? boxes) {
    if (boxes is null || boxes.Count == 0)
      return MailPolicyScope.Client;
    if (boxes.Any(static box => !box.IsLocalStore))
      return MailPolicyScope.Server;
    return MailPolicyScope.Client;
  }
}
