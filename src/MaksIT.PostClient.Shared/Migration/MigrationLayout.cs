namespace MaksIT.PostClient.Shared.Migration;


/// <summary>
/// Which Postclient roots Easy Migration packs or restores.
/// Client = profile + local stores. Server = Api shared machine store.
/// </summary>
public enum MigrationKind {
  /// <summary>Legacy full bundle (client + shared). Used by older .postbundle files.</summary>
  Both = 0,

  /// <summary>Local archives, UI settings, and user secrets only.</summary>
  Client = 1,

  /// <summary>Machine shared mail store used by Postclient Api.</summary>
  Server = 2
}


/// <summary>
/// Folders Easy Migration reads and writes. On Windows config and data are often the same directory.
/// </summary>
public sealed class MigrationLayout {
  public MigrationKind Kind { get; init; } = MigrationKind.Both;

  public required string ConfigDirectory { get; init; }

  public required string DataDirectory { get; init; }

  public required string SharedDirectory { get; init; }

  public bool IncludesClient =>
    Kind is MigrationKind.Both or MigrationKind.Client;

  public bool IncludesServer =>
    Kind is MigrationKind.Both or MigrationKind.Server;

  /// <summary>Full legacy layout (client profile + shared Api store).</summary>
  public static MigrationLayout Local() =>
    new() {
      Kind = MigrationKind.Both,
      ConfigDirectory = AppPaths.ConfigDirectory(),
      DataDirectory = AppPaths.DataDirectory(),
      SharedDirectory = SharedMailPaths.Root()
    };

  /// <summary>Local stores and this user profile only.</summary>
  public static MigrationLayout Client() =>
    new() {
      Kind = MigrationKind.Client,
      ConfigDirectory = AppPaths.ConfigDirectory(),
      DataDirectory = AppPaths.DataDirectory(),
      SharedDirectory = SharedMailPaths.Root()
    };

  /// <summary>Api machine store (caselle server, regole machine, service secrets).</summary>
  public static MigrationLayout Server() =>
    new() {
      Kind = MigrationKind.Server,
      ConfigDirectory = AppPaths.ConfigDirectory(),
      DataDirectory = AppPaths.DataDirectory(),
      SharedDirectory = SharedMailPaths.Root()
    };
}
