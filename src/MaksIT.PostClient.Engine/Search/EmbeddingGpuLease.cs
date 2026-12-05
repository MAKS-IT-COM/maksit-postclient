namespace MaksIT.PostClient.Engine.Search;


/// <summary>
/// Cross-process DirectML lease so UI and Api on the same PC do not both pin the GPU.
/// Uses a Global mutex (visible to LocalSystem service and interactive users).
/// </summary>
public sealed class EmbeddingGpuLease : IDisposable {
  public const string MutexName = @"Global\MaksIT.PostClient.EmbeddingGpu";

  private readonly Mutex _mutex;
  private bool _held;

  private EmbeddingGpuLease(Mutex mutex) {
    _mutex = mutex;
    _held = true;
  }

  public string Role { get; private init; } = "";

  /// <summary>Tries to take the GPU. Returns null when another Postclient process already holds it.</summary>
  public static EmbeddingGpuLease? TryAcquire(string role) {
    Mutex? mutex = null;
    try {
      mutex = new Mutex(false, MutexName, out _);
      if (!mutex.WaitOne(0)) {
        mutex.Dispose();
        return null;
      }

      return new EmbeddingGpuLease(mutex) { Role = string.IsNullOrWhiteSpace(role) ? "postclient" : role.Trim() };
    }
    catch (AbandonedMutexException) {
      // Previous holder crashed; we now own it.
      if (mutex is null)
        return null;
      return new EmbeddingGpuLease(mutex) { Role = string.IsNullOrWhiteSpace(role) ? "postclient" : role.Trim() };
    }
    catch (Exception ex) {
      AppLog.Write("Embedding GPU lease: " + ex.Message);
      mutex?.Dispose();
      return null;
    }
  }

  public void Dispose() {
    if (!_held)
      return;
    _held = false;
    try {
      _mutex.ReleaseMutex();
    }
    catch {
    }

    _mutex.Dispose();
  }
}
