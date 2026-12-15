using Course26.ApplicationCore;
using Grpc.Core;

namespace Course26.Server;

// Browser credentials never enter JavaScript; native gRPC continues to use Bearer tokens.
public sealed class CookieAuthentication(
    ISessionStore sessions,
    IServerSecurity security,
    ServerOptions options
)
{
    const string CookieName = "course26_session";

    CookieOptions Options(HttpContext context) =>
        new()
        {
            HttpOnly = true,
            Secure = options.AuthCookieSecure || context.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true,
        };

    public async Task<string> Authorize(HttpContext context, string method)
    {
        string origin = context.Request.Headers.Origin.ToString();
        string host = context.Request.Host.Value ?? "";
        if (
            (origin != "http://" + host && origin != "https://" + host)
            || context.Request.Headers["Sec-Fetch-Site"] == "cross-site"
            || context.Request.Headers.Authorization.Count != 0
        )
            throw new RpcException(
                new Status(StatusCode.PermissionDenied, "Недопустимый источник запроса")
            );

        string token = context.Request.Cookies[CookieName] ?? "";
        if (method is not ("Login" or "Register" or "GetSalt"))
        {
            string expectedUser = context.Request.Headers["X-Course26-User"].ToString();
            // Only the initial State request can omit the current account. This prevents
            // a stale tab from modifying another account after its shared cookie changes.
            if (
                (expectedUser == "" && method != "State")
                || (
                    expectedUser != ""
                    && await sessions.GetUserAsync(security.Digest(token)) != expectedUser
                )
            )
                throw new RpcException(
                    new Status(
                        StatusCode.Unauthenticated,
                        "Сессия завершена или аккаунт изменён. Откройте страницу заново."
                    )
                );
        }
        return "Bearer " + token;
    }

    public void Complete(HttpContext context, string method, ApplicationCore.Response response)
    {
        if (method == "Login")
        {
            var cookieOptions = Options(context);
            cookieOptions.MaxAge = ChatApplication.SessionLifetime;
            cookieOptions.Expires = DateTimeOffset.UtcNow + ChatApplication.SessionLifetime;
            context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/course26.Chat/" });
            context.Response.Cookies.Append(CookieName, response.Token, cookieOptions);
            response.Token = "";
        }
        else if (method == "State" && response.User.Length > 0
            && context.Request.Cookies.TryGetValue(CookieName, out string? token))
        {
            // Old releases scoped the cookie to Chat; Auth must also receive it.
            var cookieOptions = Options(context);
            cookieOptions.MaxAge = ChatApplication.SessionLifetime;
            context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/course26.Chat/" });
            context.Response.Cookies.Append(CookieName, token, cookieOptions);
        }
        else if (method == "Logout")
        {
            context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/course26.Chat/" });
            context.Response.Cookies.Delete(CookieName, Options(context));
        }
    }
}
