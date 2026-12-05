namespace MaksIT.PostClient.Tests.Config;


public class AppConfigurationServiceTests {
  [Fact]
  public void Save_SplitsRulesRetentionAndLocalMailboxesByLocality() {
    var root = Path.Combine(Path.GetTempPath(), "postclient-cfg-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try {
      var user = new ConfigurationFileService(Path.Combine(root, "settings.json"));
      var machine = new ConfigurationFileService(Path.Combine(root, "configuration.json"));
      var app = new AppConfigurationService(user, machine);
      var server = new MailboxAccount {
        Id = "srv",
        Address = "srv@example.com",
        IncomingProtocol = MailProtocol.Imap,
        Provider = MailProvider.Imap
      };
      var local = new MailboxAccount {
        Id = "loc",
        DisplayName = "Local",
        IncomingProtocol = MailProtocol.Store,
        Provider = MailProvider.Store,
        StorePath = Path.Combine(root, "store")
      };
      var configuration = app.Current;
      configuration.Mailboxes = [server, local];
      configuration.Rules = [
        new MailRule { Id = "r-server", Name = "Server rule", MailboxId = server.Id, Enabled = true },
        new MailRule { Id = "r-client", Name = "Client rule", MailboxId = local.Id, Enabled = true }
      ];
      configuration.Retention = [
        new FolderRetention { MailboxId = server.Id, Folder = "INBOX", Days = 30 },
        new FolderRetention { MailboxId = local.Id, Folder = "INBOX", Days = 7 }
      ];
      app.Save(configuration);

      var machineFile = machine.Reload();
      Assert.Contains(machineFile.Mailboxes, m => m.Id == server.Id);
      Assert.DoesNotContain(machineFile.Mailboxes, m => m.Id == local.Id);
      Assert.Contains(machineFile.Rules, r => r.Id == "r-server");
      Assert.DoesNotContain(machineFile.Rules, r => r.Id == "r-client");
      Assert.Contains(machineFile.Retention, r => r.MailboxId == server.Id && r.Days == 30);
      Assert.DoesNotContain(machineFile.Retention, r => r.MailboxId == local.Id);

      var userFile = user.Reload();
      Assert.Contains(userFile.Mailboxes, m => m.Id == local.Id);
      Assert.DoesNotContain(userFile.Mailboxes, m => m.Id == server.Id);
      Assert.Contains(userFile.Rules, r => r.Id == "r-client");
      Assert.DoesNotContain(userFile.Rules, r => r.Id == "r-server");
      Assert.Contains(userFile.Retention, r => r.MailboxId == local.Id && r.Days == 7);
      Assert.DoesNotContain(userFile.Retention, r => r.MailboxId == server.Id);

      var merged = app.Reload();
      Assert.Equal(2, merged.Mailboxes.Count);
      Assert.Equal(2, merged.Rules.Count);
      Assert.Equal(2, merged.Retention.Count);
    }
    finally {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void Save_PreservesOtherUsersLocalStoresOnMachine() {
    var root = Path.Combine(Path.GetTempPath(), "postclient-cfg-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try {
      var user = new ConfigurationFileService(Path.Combine(root, "settings.json"));
      var machine = new ConfigurationFileService(Path.Combine(root, "configuration.json"));
      var foreignPath = Path.Combine(root, "other", AppPaths.BrandFolder, AppPaths.ProductName, "stores", "Mail");
      Directory.CreateDirectory(foreignPath);
      var foreign = new MailboxAccount {
        Id = "foreign-loc",
        DisplayName = "Other user store",
        IncomingProtocol = MailProtocol.Store,
        Provider = MailProvider.Store,
        StorePath = foreignPath
      };
      var server = new MailboxAccount {
        Id = "srv",
        Address = "srv@example.com",
        IncomingProtocol = MailProtocol.Imap,
        Provider = MailProvider.Imap
      };
      machine.Save(new Configuration { Mailboxes = [server, foreign] });

      var app = new AppConfigurationService(user, machine);
      var mine = new MailboxAccount {
        Id = "mine-loc",
        DisplayName = "Mine",
        IncomingProtocol = MailProtocol.Store,
        Provider = MailProvider.Store,
        StorePath = Path.Combine(AppPaths.DataDirectory(), "stores", "Mine")
      };
      var configuration = app.Current;
      configuration.Mailboxes = [server, mine];
      app.Save(configuration);

      var machineFile = machine.Reload();
      Assert.Contains(machineFile.Mailboxes, m => m.Id == server.Id);
      Assert.Contains(machineFile.Mailboxes, m => m.Id == foreign.Id);
      Assert.DoesNotContain(machineFile.Mailboxes, m => m.Id == mine.Id);

      var userFile = user.Reload();
      Assert.Contains(userFile.Mailboxes, m => m.Id == mine.Id);
      Assert.DoesNotContain(userFile.Mailboxes, m => m.Id == foreign.Id);

      var merged = app.Reload();
      Assert.Contains(merged.Mailboxes, m => m.Id == server.Id);
      Assert.Contains(merged.Mailboxes, m => m.Id == mine.Id);
      Assert.DoesNotContain(merged.Mailboxes, m => m.Id == foreign.Id);
    }
    finally {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void IsOwnedLocalStore_RejectsOtherProfilePostclientPath() {
    var other = Path.Combine(
      Path.GetTempPath(),
      "Users",
      "other",
      "AppData",
      "Local",
      AppPaths.BrandFolder,
      AppPaths.ProductName,
      "stores",
      "Mail");
    var box = new MailboxAccount {
      Id = "x",
      IncomingProtocol = MailProtocol.Store,
      Provider = MailProvider.Store,
      StorePath = other
    };
    Assert.False(AppConfigurationService.IsOwnedLocalStore(box));
  }

  [Fact]
  public void Save_PreservesMachineSemanticFromDisk() {
    var root = Path.Combine(Path.GetTempPath(), "postclient-cfg-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try {
      var user = new ConfigurationFileService(Path.Combine(root, "settings.json"));
      var machine = new ConfigurationFileService(Path.Combine(root, "configuration.json"));
      var app = new AppConfigurationService(user, machine);
      app.SaveServerSemantic(new SemanticSearchSettings {
        Enabled = true,
        SpamFilter = false,
        Device = SemanticDevice.Gpu
      });
      var configuration = app.Current;
      configuration.Retention = [
        new FolderRetention { MailboxId = "srv", Folder = "INBOX", Days = 14 }
      ];
      // Stale merged Semantic must not wipe SaveServerSemantic.
      configuration.Semantic = new SemanticSearchSettings {
        Enabled = false,
        SpamFilter = true,
        Device = SemanticDevice.Cpu
      };
      app.Save(configuration);

      var disk = machine.Reload().Semantic;
      Assert.True(disk.Enabled);
      Assert.False(disk.SpamFilter);
      Assert.Equal(SemanticDevice.Gpu, SemanticDevice.Normalize(disk.Device));
      Assert.Contains(machine.Current.Retention, r => r.Days == 14);
    }
    finally {
      Directory.Delete(root, recursive: true);
    }
  }

  [Fact]
  public void UpdateMailbox_PreservesRetentionAndRules() {
    var root = Path.Combine(Path.GetTempPath(), "postclient-cfg-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try {
      var path = Path.Combine(root, "configuration.json");
      var files = new ConfigurationFileService(path);
      files.Save(new Configuration {
        Mailboxes = [
          new MailboxAccount {
            Id = "srv",
            Address = "a@b.com",
            IncomingProtocol = MailProtocol.Imap,
            Provider = MailProvider.Imap,
            InitialSyncCompleted = false
          }
        ],
        Rules = [new MailRule { Id = "r1", Name = "Keep", MailboxId = "srv", Enabled = true }],
        Retention = [new FolderRetention { MailboxId = "srv", Folder = "INBOX", Days = 9 }],
        Semantic = new SemanticSearchSettings { Enabled = true, SpamFilter = false, Device = SemanticDevice.Gpu }
      });

      // Simulate a long-lived sync snapshot that still has empty policy.
      var stale = files.Reload();
      stale.Rules = [];
      stale.Retention = [];
      stale.Semantic = new SemanticSearchSettings { Enabled = false };

      var updated = files.UpdateMailbox("srv", box => box.InitialSyncCompleted = true);
      Assert.NotNull(updated);
      Assert.True(updated!.InitialSyncCompleted);

      var disk = files.Reload();
      Assert.True(disk.FindMailbox("srv")!.InitialSyncCompleted);
      Assert.Contains(disk.Rules, r => r.Id == "r1");
      Assert.Contains(disk.Retention, r => r.Days == 9);
      Assert.False(disk.Semantic.SpamFilter);
      Assert.Equal(SemanticDevice.Gpu, SemanticDevice.Normalize(disk.Semantic.Device));
    }
    finally {
      Directory.Delete(root, recursive: true);
    }
  }
}
