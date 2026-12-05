using MaksIT.Results;


namespace MaksIT.PostClient.Shared.Migration;


/// <summary>
/// Moves server mailboxes, rules, and secrets from the user profile into the shared machine store
/// used by the WebAPI host.
/// </summary>
public static class MachineStoreMigration {
  public static Result Apply(AppConfigurationService files, ISecretStore secrets) {
    ArgumentNullException.ThrowIfNull(files);
    ArgumentNullException.ThrowIfNull(secrets);
    try {
      Directory.CreateDirectory(SharedMailPaths.Root());
      Directory.CreateDirectory(SharedMailPaths.AccountsDirectory());
      var user = files.UserFiles.Reload();
      var machine = files.MachineFiles.Reload();
      var mergedMailboxes = MergeMailboxes(user.Mailboxes, machine.Mailboxes);
      var moved = 0;
      foreach (var box in mergedMailboxes) {
        if (box.IsLocalStore)
          continue;
        var placed = PlaceShared(box, user.Mailboxes);
        if (!placed.IsSuccess)
          return placed;
        var published = PublishSecrets(secrets, box.Id);
        if (!published.IsSuccess)
          return published;
        box.Shared = true;
        box.ArchiveStoreId = "";
        moved++;
      }

      var combined = new Configuration {
        Mailboxes = mergedMailboxes,
        GoogleClientId = First(machine.GoogleClientId, user.GoogleClientId),
        MicrosoftClientId = First(machine.MicrosoftClientId, user.MicrosoftClientId),
        Features = (machine.Features?.Enabled?.Count ?? 0) > 0
          ? machine.Features!
          : user.Features ?? new FeatureSettings(),
        Semantic = machine.Semantic ?? user.Semantic ?? new SemanticSearchSettings(),
        Rules = MergeRules(user.Rules, machine.Rules),
        Retention = MergeRetention(user.Retention, machine.Retention),
        installType = user.installType,
        SelectedMailboxId = user.SelectedMailboxId,
        UnwrapEnvelope = user.UnwrapEnvelope,
        ReadingBodyKind = user.ReadingBodyKind,
        ReadingLayout = user.ReadingLayout,
        Layout = user.Layout,
        GroupConversations = user.GroupConversations,
        BlockRemoteContent = user.BlockRemoteContent,
        Language = user.Language,
        WhatsNewSeenVersion = user.WhatsNewSeenVersion
      };
      // Server rules/retention -> machine; local-store mailboxes/rules/retention stay in the user profile.
      // Save preserves other Windows users' local-store rows still listed on the machine file.
      files.Save(combined);
      AppLog.Write(
        "Machine store migration: " + moved + " mailbox(es) under " + SharedMailPaths.Root());
      return Result.Ok();
    }
    catch (Exception ex) {
      return Result.BadRequest(ex.Message);
    }
  }

  private static Result PlaceShared(MailboxAccount box, IReadOnlyList<MailboxAccount> mailboxes) {
    var central = SharedMailPaths.AccountDirectory(box.Id);
    var privateRoot = Path.Combine(AppPaths.AccountsDirectory(), box.Id);
    var sharedExists = File.Exists(SharedMailPaths.AccountFile(box.Id))
      || File.Exists(Path.Combine(central, "mail.db"));
    var privateExists = Directory.Exists(privateRoot)
      && Directory.GetFileSystemEntries(privateRoot).Length > 0;
    if (sharedExists && privateExists) {
      var sharedDb = Path.Combine(central, "mail.db");
      var privateDb = Path.Combine(privateRoot, "mail.db");
      var preferPrivate = PreferPrivateArchive(privateDb, sharedDb);
      if (preferPrivate) {
        var moved = SharedMailboxStore.Place(box, shared: true, privateRoot);
        if (!moved.IsSuccess)
          return moved;
      }
      else {
        var published = SharedMailboxStore.Place(box, shared: true, central);
        if (!published.IsSuccess)
          return published;
        TryDeleteDirectory(privateRoot);
      }

      return Result.Ok();
    }

    var placeRoot = privateExists ? privateRoot : (sharedExists ? central : privateRoot);
    var placed = SharedMailboxStore.Place(box, shared: true, placeRoot);
    if (!placed.IsSuccess)
      return placed;
    if (!placeRoot.Equals(central, StringComparison.OrdinalIgnoreCase))
      TryDeleteDirectory(privateRoot);
    return Result.Ok();
  }

  private static bool PreferPrivateArchive(string privateDb, string sharedDb) {
    if (!File.Exists(privateDb))
      return false;
    if (!File.Exists(sharedDb))
      return true;
    var privateInfo = new FileInfo(privateDb);
    var sharedInfo = new FileInfo(sharedDb);
    if (privateInfo.Length > sharedInfo.Length * 1.05
        && privateInfo.LastWriteTimeUtc >= sharedInfo.LastWriteTimeUtc.AddHours(-1))
      return true;
    return privateInfo.LastWriteTimeUtc > sharedInfo.LastWriteTimeUtc
      && privateInfo.Length >= sharedInfo.Length * 0.95;
  }

  private static void TryDeleteDirectory(string path) {
    try {
      if (Directory.Exists(path))
        Directory.Delete(path, recursive: true);
    }
    catch {
    }
  }

  private static Result PublishSecrets(ISecretStore secrets, string mailboxId) {
    if (secrets is LayeredSecretStore layered)
      return layered.PublishMailbox(mailboxId);
    return SharedSecretStore.PublishMailbox(secrets, mailboxId);
  }

  private static List<MailboxAccount> MergeMailboxes(
    IReadOnlyList<MailboxAccount> user,
    IReadOnlyList<MailboxAccount> machine) {
    var map = new Dictionary<string, MailboxAccount>(StringComparer.OrdinalIgnoreCase);
    foreach (var box in machine)
      map[box.Id] = Clone(box);
    foreach (var box in user) {
      if (map.ContainsKey(box.Id))
        continue;
      map[box.Id] = Clone(box);
    }

    foreach (var shared in SharedMailboxStore.List()) {
      if (map.ContainsKey(shared.Id))
        continue;
      map[shared.Id] = Clone(shared);
    }

    return [.. map.Values];
  }

  private static List<MailRule> MergeRules(IReadOnlyList<MailRule>? user, IReadOnlyList<MailRule>? machine) {
    var map = new Dictionary<string, MailRule>(StringComparer.OrdinalIgnoreCase);
    foreach (var rule in machine ?? [])
      map[RuleKey(rule)] = rule;
    foreach (var rule in user ?? []) {
      var key = RuleKey(rule);
      if (!map.ContainsKey(key))
        map[key] = rule;
    }

    return [.. map.Values.OrderBy(r => r.Sequence).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
  }

  private static List<FolderRetention> MergeRetention(
    IReadOnlyList<FolderRetention>? user,
    IReadOnlyList<FolderRetention>? machine) {
    var map = new Dictionary<string, FolderRetention>(StringComparer.OrdinalIgnoreCase);
    foreach (var row in machine ?? [])
      map[row.MailboxId + "\n" + row.Folder] = row;
    foreach (var row in user ?? []) {
      var key = row.MailboxId + "\n" + row.Folder;
      if (!map.ContainsKey(key))
        map[key] = row;
    }

    return [.. map.Values];
  }

  private static string RuleKey(MailRule rule) =>
    !string.IsNullOrWhiteSpace(rule.Id) ? rule.Id : rule.Name + ":" + rule.Sequence;

  private static MailboxAccount Clone(MailboxAccount box) =>
    System.Text.Json.JsonSerializer.Deserialize<MailboxAccount>(
      System.Text.Json.JsonSerializer.Serialize(box))
    ?? box;

  private static string First(string a, string b) =>
    !string.IsNullOrWhiteSpace(a) ? a : b ?? "";
}
