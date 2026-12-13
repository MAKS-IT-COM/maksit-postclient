using MailKit;
using MailKit.Security;


namespace MaksIT.PostClient.Engine.Auth;


internal static class MailKitAuth {
  public static Task AuthenticateAsync(
    MailService client,
    MailboxAccount account,
    MailAuthMaterial material,
    CancellationToken cancellationToken) {
    if (material.UseOAuth) {
      var user = OAuthPkce.ResolveOAuthLoginName(
        account.LoginName,
        account.AuthKind,
        account.Provider,
        material.AccessToken);
      return client.AuthenticateAsync(
        new SaslMechanismOAuth2(user, material.AccessToken),
        cancellationToken);
    }

    client.AuthenticationMechanisms.Remove("XOAUTH2");
    client.AuthenticationMechanisms.Remove("XOAUTH");
    return client.AuthenticateAsync(account.LoginName, material.Password, cancellationToken);
  }
}
