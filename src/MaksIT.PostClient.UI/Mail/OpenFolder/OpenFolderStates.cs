namespace MaksIT.PostClient.UI.Mail.OpenFolder;


public interface IOpenFolderState {
  string Name { get; }
}


public sealed class IdleOpenFolderState : IOpenFolderState {
  public static IdleOpenFolderState Instance { get; } = new();

  public string Name => "Idle";
}


public sealed class OpeningOpenFolderState : IOpenFolderState {
  public static OpeningOpenFolderState Instance { get; } = new();

  public string Name => "Opening";
}


public sealed class ReadyOpenFolderState : IOpenFolderState {
  public static ReadyOpenFolderState Instance { get; } = new();

  public string Name => "Ready";
}


public sealed class ReloadingOpenFolderState : IOpenFolderState {
  public static ReloadingOpenFolderState Instance { get; } = new();

  public string Name => "Reloading";
}
