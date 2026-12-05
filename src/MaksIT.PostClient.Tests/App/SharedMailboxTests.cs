namespace MaksIT.PostClient.Tests.App;


[Collection(ProcessEnvironment.Name)]
public class SharedMailboxTests {
  [Fact]
  public void SharedMailLeavesTheUserProfile() {
    var previous = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var root = Path.Combine(Path.GetTempPath(), "postclient-shared-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, root);
    try {
      var box = new MailboxAccount { Id = "box1", Address = "shared@example.com" };
      Assert.StartsWith(root, SharedMailPaths.AccountDirectory(box.Id), StringComparison.OrdinalIgnoreCase);
      var privateRoot = Path.Combine(AppPaths.AccountsDirectory(), box.Id);
      Directory.CreateDirectory(privateRoot);
      File.WriteAllText(Path.Combine(privateRoot, "mail.db"), "x");
      var placed = SharedMailboxStore.Place(box, shared: true, privateRoot);
      Assert.True(placed.IsSuccess);
      Assert.True(File.Exists(SharedMailPaths.AccountFile(box.Id)));
      Assert.True(File.Exists(Path.Combine(SharedMailPaths.AccountDirectory(box.Id), "mail.db")));
      Assert.False(Directory.Exists(privateRoot));
      var configuration = new Configuration();
      Assert.True(SharedMailboxStore.MergeMissing(configuration));
      Assert.Equal("box1", configuration.Mailboxes[0].Id);
      Assert.True(configuration.Mailboxes[0].Shared);
      Assert.Equal(
        SharedMailPaths.AccountDirectory(box.Id),
        MailArchiveLayout.MailRoot(configuration.Mailboxes[0], configuration.Mailboxes));
    }
    finally {
      Environment.SetEnvironmentVariable(SharedMailPaths.Env, previous);
      if (Directory.Exists(root))
        Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void ServerMailAlwaysUsesSharedRoot() {
    var previous = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var root = Path.Combine(Path.GetTempPath(), "postclient-layout-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, root);
    try {
      var box = new MailboxAccount { Id = "box2", Address = "a@b.com" };
      Assert.Equal(
        SharedMailPaths.AccountDirectory(box.Id),
        MailArchiveLayout.MailRoot(box, [box]));
    }
    finally {
      Environment.SetEnvironmentVariable(SharedMailPaths.Env, previous);
    }
  }

  [Fact]
  public void MachineMigrationMovesPrivateArchiveIntoShared() {
    var previous = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var root = Path.Combine(Path.GetTempPath(), "postclient-migrate-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, root);
    var privateRoot = Path.Combine(AppPaths.AccountsDirectory(), "mine");
    try {
      if (Directory.Exists(privateRoot))
        Directory.Delete(privateRoot, recursive: true);
      Directory.CreateDirectory(privateRoot);
      File.WriteAllText(Path.Combine(privateRoot, "mail.db"), "payload");
      var user = new ConfigurationFileService(Path.Combine(root, "user-settings.json"));
      var configuration = user.Current;
      configuration.Mailboxes = [
        new MailboxAccount { Id = "mine", Address = "mine@example.com", Shared = false }
      ];
      configuration.Rules = [
        new MailRule { Id = "r1", Name = "Move news", Enabled = true, Sequence = 1 }
      ];
      user.Save(configuration);
      var app = new AppConfigurationService(user, new ConfigurationFileService(SharedMailPaths.ConfigurationFile()));
      var secrets = new LayeredSecretStore(
        new FileSecretStore(Path.Combine(root, "secrets.bin")),
        new SharedSecretStore());
      Assert.True(MachineStoreMigration.Apply(app, secrets).IsSuccess);
      Assert.True(File.Exists(SharedMailPaths.AccountFile("mine")));
      Assert.Equal("payload", File.ReadAllText(Path.Combine(SharedMailPaths.AccountDirectory("mine"), "mail.db")));
      Assert.False(Directory.Exists(privateRoot));
      var reloaded = app.Reload();
      Assert.Single(reloaded.Mailboxes);
      Assert.True(reloaded.Mailboxes[0].Shared);
      Assert.Single(reloaded.Rules);
    }
    finally {
      Environment.SetEnvironmentVariable(SharedMailPaths.Env, previous);
      if (Directory.Exists(root))
        Directory.Delete(root, recursive: true);
      if (Directory.Exists(privateRoot))
        Directory.Delete(privateRoot, recursive: true);
    }
  }

  [Fact]
  public void SharedPlaceKeepsArchiveUnderSharedRoot() {
    var previous = Environment.GetEnvironmentVariable(SharedMailPaths.Env);
    var root = Path.Combine(Path.GetTempPath(), "postclient-toggle-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable(SharedMailPaths.Env, root);
    var box = new MailboxAccount { Id = "toggle", Address = "toggle@example.com" };
    var privateRoot = Path.Combine(AppPaths.AccountsDirectory(), box.Id);
    try {
      if (Directory.Exists(privateRoot))
        Directory.Delete(privateRoot, recursive: true);
      Directory.CreateDirectory(privateRoot);
      File.WriteAllText(Path.Combine(privateRoot, "mail.db"), "live");
      Assert.True(SharedMailboxStore.Place(box, shared: true, privateRoot).IsSuccess);
      var sharedDb = Path.Combine(SharedMailPaths.AccountDirectory(box.Id), "mail.db");
      Assert.Equal("live", File.ReadAllText(sharedDb));
      Assert.False(Directory.Exists(privateRoot));
      Assert.Equal(
        SharedMailPaths.AccountDirectory(box.Id),
        MailArchiveLayout.MailRoot(box, [box]));
    }
    finally {
      Environment.SetEnvironmentVariable(SharedMailPaths.Env, previous);
      if (Directory.Exists(root))
        Directory.Delete(root, recursive: true);
      if (Directory.Exists(privateRoot))
        Directory.Delete(privateRoot, recursive: true);
    }
  }
}
