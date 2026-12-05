namespace MaksIT.PostClient.Engine.Mail;


public sealed class HubBackoffState {
  public int Failures { get; set; }

  public DateTimeOffset NextAttemptUtc { get; set; }

  public string LastError { get; set; } = "";
}
