using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using MaksIT.PostClient.Shared.Auth;


namespace MaksIT.PostClient;


/// <summary>
/// Requires Bearer Api key on /api/* except live health and pairing status.
/// </summary>
public static class ApiPairingAuth {
  public static void Use(WebApplication app) {
    app.Use(async (context, next) => {
      var path = context.Request.Path.Value ?? "";
      if (IsAnonymous(path)) {
        await next().ConfigureAwait(false);
        return;
      }

      if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)) {
        await next().ConfigureAwait(false);
        return;
      }

      var expected = ReadMachineApiKey();
      if (string.IsNullOrWhiteSpace(expected)) {
        await WriteProblemAsync(
          context,
          StatusCodes.Status503ServiceUnavailable,
          "Api key is not provisioned.").ConfigureAwait(false);
        return;
      }

      if (!TryReadBearer(context.Request, out var presented)
          || !FixedTimeEquals(presented, expected)) {
        await WriteProblemAsync(
          context,
          StatusCodes.Status401Unauthorized,
          "Invalid or missing Api key.").ConfigureAwait(false);
        return;
      }

      await next().ConfigureAwait(false);
    });
  }

  private static bool IsAnonymous(string path) =>
    path.Equals("/health/live", StringComparison.OrdinalIgnoreCase)
    || path.Equals("/api/pairing/status", StringComparison.OrdinalIgnoreCase);

  private static string? ReadMachineApiKey() {
    var store = new SharedSecretStore();
    var result = store.Get(FileSecretStore.ApiKeySecretKey);
    return result.IsSuccess && !string.IsNullOrWhiteSpace(result.Value) ? result.Value : null;
  }

  private static bool TryReadBearer(HttpRequest request, out string token) {
    token = "";
    if (!request.Headers.TryGetValue("Authorization", out var header))
      return false;
    var value = header.ToString();
    const string prefix = "Bearer ";
    if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
      return false;
    token = value[prefix.Length..].Trim();
    return token.Length > 0;
  }

  private static bool FixedTimeEquals(string left, string right) {
    var a = Encoding.UTF8.GetBytes(left);
    var b = Encoding.UTF8.GetBytes(right);
    return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
  }

  private static async Task WriteProblemAsync(HttpContext context, int status, string detail) {
    context.Response.StatusCode = status;
    context.Response.ContentType = "application/problem+json";
    var problem = new ProblemDetails {
      Status = status,
      Title = "An error occurred",
      Detail = detail
    };
    await JsonSerializer.SerializeAsync(
      context.Response.Body,
      problem,
      new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })
      .ConfigureAwait(false);
  }
}
