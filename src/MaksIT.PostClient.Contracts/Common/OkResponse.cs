using MaksIT.Core.Abstractions.Webapi;


namespace MaksIT.PostClient.Contracts.Common;


public class OkResponse : ResponseModelBase {
  public bool Ok { get; init; } = true;
}
