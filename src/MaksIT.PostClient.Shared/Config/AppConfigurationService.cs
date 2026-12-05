namespace MaksIT.PostClient.Shared.Config;


/// <summary>
/// Merges machine mail config with per-user UI prefs and local-store policy.
/// Machine file (Api): server mailboxes, server rules, server retention.
/// User profile: layout prefs, local-store mailboxes, rules/retention for local archives.
/// </summary>
public sealed class AppConfigurationService {
  private readonly ConfigurationFileService _user;
  private readonly ConfigurationFileService _machine;
  private Configuration _current;

  public AppConfigurationService(
    ConfigurationFileService? user = null,
    ConfigurationFileService? machine = null) {
    _user = user ?? new ConfigurationFileService();
    _machine = machine ?? new ConfigurationFileService(SharedMailPaths.ConfigurationFile());
    _current = Merge(_user.Current, _machine.Current);
    _current.EnsureDefaults();
  }

  public string UserFilePath => _user.FilePath;

  public string MachineFilePath => _machine.FilePath;

  public Configuration Current => _current;

  public bool FileExisted => _user.FileExisted || _machine.FileExisted;

  public Configuration Reload() {
    var user = _user.Reload();
    var machine = _machine.Reload();
    _current = Merge(user, machine);
    _current.EnsureDefaults();
    return _current;
  }

  public void Save(Configuration configuration) {
    ArgumentNullException.ThrowIfNull(configuration);
    configuration.EnsureDefaults();
    // Current.Semantic is the machine/server slice after Merge; keep client RAG prefs on the user file.
    var priorUserSemantic = _user.Reload().Semantic;
    var priorMachine = _machine.Reload();
    var machine = TakeMachine(configuration, priorMachine);
    // Server RAG is owned by SaveServerSemantic; do not clobber it from a stale merged Current.
    machine.Semantic = priorMachine.Semantic ?? new SemanticSearchSettings();
    machine.Semantic.Normalize();
    var user = TakeUser(configuration);
    user.Semantic = priorUserSemantic;
    _machine.Save(machine);
    _user.Save(user);
    _current = Merge(_user.Current, _machine.Current);
    _current.EnsureDefaults();
  }

  /// <summary>Writes client (local-archive) RAG settings into the user profile.</summary>
  public void SaveClientSemantic(SemanticSearchSettings settings) {
    ArgumentNullException.ThrowIfNull(settings);
    settings.Normalize();
    var user = _user.Reload();
    user.Semantic = settings;
    _user.Save(user);
    _current = Merge(_user.Current, _machine.Current);
    _current.EnsureDefaults();
  }

  /// <summary>Writes server RAG settings into the Api machine config.</summary>
  public void SaveServerSemantic(SemanticSearchSettings settings) {
    ArgumentNullException.ThrowIfNull(settings);
    settings.Normalize();
    var machine = _machine.Reload();
    machine.Semantic = settings;
    _machine.Save(machine);
    _current = Merge(_user.Current, _machine.Current);
    _current.EnsureDefaults();
  }

  public SemanticSearchSettings ClientSemantic() {
    var settings = _user.Current.Semantic ?? new SemanticSearchSettings();
    settings.Normalize();
    return settings;
  }

  public SemanticSearchSettings ServerSemantic() {
    var settings = _machine.Current.Semantic ?? new SemanticSearchSettings();
    settings.Normalize();
    return settings;
  }

  public void SaveMachine(Configuration machineSlice) {
    ArgumentNullException.ThrowIfNull(machineSlice);
    machineSlice.EnsureDefaults();
    var priorMachine = _machine.Reload();
    _machine.Save(TakeMachine(machineSlice, priorMachine));
    _current = Merge(_user.Current, _machine.Current);
    _current.EnsureDefaults();
  }

  public ConfigurationFileService MachineFiles => _machine;

  public ConfigurationFileService UserFiles => _user;

  /// <summary>True when the mailbox is a local PST/folder store (client policy).</summary>
  public static bool IsClientMailbox(string? mailboxId, IReadOnlyList<MailboxAccount>? mailboxes) {
    if (string.IsNullOrWhiteSpace(mailboxId) || mailboxes is null || mailboxes.Count == 0)
      return false;
    var box = mailboxes.FirstOrDefault(m =>
      m.Id.Equals(mailboxId.Trim(), StringComparison.OrdinalIgnoreCase));
    return box?.IsLocalStore == true;
  }

  /// <summary>
  /// Local store owned by this Windows profile (under this user's data dir, or a custom path
  /// not under another profile's Postclient folder).
  /// </summary>
  public static bool IsOwnedLocalStore(MailboxAccount box) {
    ArgumentNullException.ThrowIfNull(box);
    if (!box.IsLocalStore)
      return false;
    if (string.IsNullOrWhiteSpace(box.StorePath))
      return true;
    try {
      var data = Path.GetFullPath(AppPaths.DataDirectory())
        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
      var store = Path.GetFullPath(box.StorePath.Trim());
      var prefix = data + Path.DirectorySeparatorChar;
      if (store.Equals(data, StringComparison.OrdinalIgnoreCase)
          || store.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        return true;

      var marker = Path.Combine(AppPaths.BrandFolder, AppPaths.ProductName);
      if (store.Contains(marker, StringComparison.OrdinalIgnoreCase))
        return false;
      return true;
    }
    catch {
      return true;
    }
  }

  public static Configuration Merge(Configuration user, Configuration machine) {
    ArgumentNullException.ThrowIfNull(user);
    ArgumentNullException.ThrowIfNull(machine);
    return new Configuration {
      installType = user.installType,
      SelectedMailboxId = user.SelectedMailboxId,
      Mailboxes = MergeMailboxes(user.Mailboxes, machine.Mailboxes),
      UnwrapEnvelope = user.UnwrapEnvelope,
      ReadingBodyKind = user.ReadingBodyKind,
      ReadingLayout = user.ReadingLayout,
      Layout = user.Layout,
      GroupConversations = user.GroupConversations,
      BlockRemoteContent = user.BlockRemoteContent,
      Language = user.Language,
      WhatsNewSeenVersion = user.WhatsNewSeenVersion,
      GoogleClientId = First(machine.GoogleClientId, user.GoogleClientId),
      MicrosoftClientId = First(machine.MicrosoftClientId, user.MicrosoftClientId),
      Features = machine.Features ?? user.Features,
      // Current.Semantic exposes the Api/server slice; client RAG is UserFiles.Semantic.
      Semantic = machine.Semantic ?? new SemanticSearchSettings(),
      Rules = ConcatRules(machine.Rules, user.Rules),
      Retention = ConcatRetention(machine.Retention, user.Retention)
    };
  }

  public static Configuration TakeMachine(Configuration source, Configuration? priorMachine = null) {
    ArgumentNullException.ThrowIfNull(source);
    var boxes = source.Mailboxes ?? [];
    var server = boxes.Where(static box => !box.IsLocalStore).ToList();
    var foreignLocals = (priorMachine?.Mailboxes ?? [])
      .Where(static box => box.IsLocalStore && !IsOwnedLocalStore(box))
      .ToList();
    var map = new Dictionary<string, MailboxAccount>(StringComparer.OrdinalIgnoreCase);
    foreach (var box in server)
      map[box.Id] = box;
    foreach (var box in foreignLocals) {
      if (!map.ContainsKey(box.Id))
        map[box.Id] = box;
    }

    return new Configuration {
      Mailboxes = [.. map.Values],
      GoogleClientId = source.GoogleClientId,
      MicrosoftClientId = source.MicrosoftClientId,
      Features = source.Features,
      Semantic = source.Semantic,
      Rules = [.. (source.Rules ?? []).Where(r => !IsClientMailbox(r.MailboxId, boxes))],
      Retention = [.. (source.Retention ?? []).Where(r => !IsClientMailbox(r.MailboxId, boxes))]
    };
  }

  public static Configuration TakeUser(Configuration source) {
    ArgumentNullException.ThrowIfNull(source);
    var boxes = source.Mailboxes ?? [];
    return new Configuration {
      installType = source.installType,
      SelectedMailboxId = source.SelectedMailboxId,
      UnwrapEnvelope = source.UnwrapEnvelope,
      ReadingBodyKind = source.ReadingBodyKind,
      ReadingLayout = source.ReadingLayout,
      Layout = source.Layout,
      GroupConversations = source.GroupConversations,
      BlockRemoteContent = source.BlockRemoteContent,
      Language = source.Language,
      WhatsNewSeenVersion = source.WhatsNewSeenVersion,
      Mailboxes = [.. boxes.Where(IsOwnedLocalStore)],
      Rules = [.. (source.Rules ?? []).Where(r => IsClientMailbox(r.MailboxId, boxes))],
      Retention = [.. (source.Retention ?? []).Where(r => IsClientMailbox(r.MailboxId, boxes))]
    };
  }

  private static List<MailboxAccount> MergeMailboxes(
    IReadOnlyList<MailboxAccount>? user,
    IReadOnlyList<MailboxAccount>? machine) {
    var map = new Dictionary<string, MailboxAccount>(StringComparer.OrdinalIgnoreCase);
    foreach (var box in machine ?? []) {
      if (box.IsLocalStore) {
        if (IsOwnedLocalStore(box))
          map[box.Id] = box;
        continue;
      }

      map[box.Id] = box;
    }

    foreach (var box in user ?? []) {
      if (!box.IsLocalStore || !IsOwnedLocalStore(box))
        continue;
      map[box.Id] = box;
    }

    return [.. map.Values];
  }

  private static List<MailRule> ConcatRules(IReadOnlyList<MailRule>? machine, IReadOnlyList<MailRule>? user) {
    var map = new Dictionary<string, MailRule>(StringComparer.OrdinalIgnoreCase);
    foreach (var rule in machine ?? [])
      map[RuleKey(rule)] = rule;
    foreach (var rule in user ?? [])
      map[RuleKey(rule)] = rule;
    return [.. map.Values.OrderBy(r => r.Sequence).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
  }

  private static List<FolderRetention> ConcatRetention(
    IReadOnlyList<FolderRetention>? machine,
    IReadOnlyList<FolderRetention>? user) {
    var map = new Dictionary<string, FolderRetention>(StringComparer.OrdinalIgnoreCase);
    foreach (var row in machine ?? [])
      map[RetentionKey(row)] = row;
    foreach (var row in user ?? [])
      map[RetentionKey(row)] = row;
    return [.. map.Values];
  }

  private static string RuleKey(MailRule rule) =>
    !string.IsNullOrWhiteSpace(rule.Id) ? rule.Id : rule.Name + ":" + rule.Sequence;

  private static string RetentionKey(FolderRetention row) =>
    row.MailboxId + "\n" + row.Folder;

  private static string First(string a, string b) =>
    !string.IsNullOrWhiteSpace(a) ? a : b ?? "";
}
