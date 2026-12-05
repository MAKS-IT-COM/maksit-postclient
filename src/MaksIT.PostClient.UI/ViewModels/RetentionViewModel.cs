using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;


namespace MaksIT.PostClient.UI.ViewModels;


public sealed class RetentionRowViewModel : ObservableObject {
  public required string MailboxId { get; init; }

  public required string MailboxLabel { get; init; }

  public required string Folder { get; init; }

  public required bool IsTrash { get; init; }

  public required bool IsClient { get; init; }

  public string ActionLabel =>
    IsTrash ? UiLocale.Copy.RetentionPurge : UiLocale.Copy.RetentionToTrash;

  private int _days;

  public int Days {
    get => _days;
    set => SetProperty(ref _days, Math.Max(0, value));
  }
}


public sealed partial class RetentionViewModel : ObservableObject {
  private readonly AppConfigurationService _files;
  private readonly Func<MailPolicyScope, Task> _run;
  private readonly List<RetentionRowViewModel> _all = [];

  public RetentionViewModel(
    AppConfigurationService files,
    IEnumerable<MailboxAccount> mailboxes,
    Func<string, IReadOnlyList<(string Name, string FullName)>> folders,
    Func<MailPolicyScope, Task> run,
    string? preferredMailboxId = null) {
    _files = files;
    _run = run;
    var boxes = mailboxes.ToList();
    var saved = files.Current.Retention ?? [];
    foreach (var box in boxes) {
      var listed = folders(box.Id);
      var names = listed.Count > 0
        ? listed.Select(f => f.FullName).ToList()
        : MailArchiveLayout.SystemFolders.ToList();
      if (!names.Any(folder => MailRetention.IsTrash(folder)))
        names.Add(MailRetention.TrashFolder);
      foreach (var folder in names.Distinct(StringComparer.OrdinalIgnoreCase)) {
        var rule = saved.FirstOrDefault(r =>
          r.MailboxId.Equals(box.Id, StringComparison.OrdinalIgnoreCase)
          && r.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
        _all.Add(new RetentionRowViewModel {
          MailboxId = box.Id,
          MailboxLabel = box.Label,
          Folder = folder,
          IsTrash = MailRetention.IsTrash(folder),
          IsClient = box.IsLocalStore,
          Days = rule?.Days ?? 0
        });
      }
    }

    Scopes = [
      new ChoiceRow { Id = nameof(MailPolicyScope.Server), Title = ApiPlacementPresentation.ServerScopeTitle(Copy) },
      new ChoiceRow { Id = nameof(MailPolicyScope.Client), Title = Copy.RulesScopeClient }
    ];
    Scope = DefaultScope(boxes, preferredMailboxId);
    RebuildVisible();
  }

  public UiCopy Copy =>
    UiLocale.Copy;

  public string ApiPlacementTitle =>
    ApiPlacementPresentation.Title(Copy);

  public string ApiPlacementHint =>
    ApiPlacementPresentation.Hint(Copy);

  public IReadOnlyList<ChoiceRow> Scopes { get; }

  public ObservableCollection<RetentionRowViewModel> Rows { get; } = [];

  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ScopeHint))]
  [NotifyPropertyChangedFor(nameof(SelectedScopeRow))]
  private MailPolicyScope scope = MailPolicyScope.Server;

  public string ScopeHint =>
    Scope == MailPolicyScope.Client ? Copy.RetentionHintClient : Copy.RetentionHintServer;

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

  partial void OnScopeChanged(MailPolicyScope value) =>
    RebuildVisible();

  public void Persist() {
    var configuration = _files.Current;
    configuration.Retention = _all
      .Select(r => new FolderRetention {
        MailboxId = r.MailboxId,
        Folder = r.Folder,
        Days = r.Days
      })
      .ToList();
    _files.Save(configuration);
  }

  [RelayCommand]
  private async Task RunAsync() {
    Persist();
    await _run(Scope);
  }

  private void RebuildVisible() {
    Rows.Clear();
    var client = Scope == MailPolicyScope.Client;
    foreach (var row in _all.Where(r => r.IsClient == client))
      Rows.Add(row);
  }

  private static MailPolicyScope DefaultScope(IReadOnlyList<MailboxAccount> boxes, string? preferredMailboxId) {
    if (!string.IsNullOrWhiteSpace(preferredMailboxId)
        && AppConfigurationService.IsClientMailbox(preferredMailboxId, boxes))
      return MailPolicyScope.Client;
    if (boxes.Any(box => !box.IsLocalStore))
      return MailPolicyScope.Server;
    return MailPolicyScope.Client;
  }
}
