namespace MaksIT.PostClient.Engine.Search;


/// <summary>
/// Which mailboxes keyword/RAG indexing may touch.
/// Desktop UI uses ClientOnly; Postclient Api uses ServerOnly.
/// </summary>
public enum SemanticIndexKind {
  All = 0,
  ClientOnly = 1,
  ServerOnly = 2
}
