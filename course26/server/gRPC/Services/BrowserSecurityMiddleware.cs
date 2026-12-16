namespace Course26.Server;

public sealed class BrowserSecurityMiddleware : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers.ContentSecurityPolicy =
            "default-src 'self'; script-src 'self'; worker-src 'self'; "
            + "img-src 'self' blob:; media-src blob:; style-src 'self'; "
            + "connect-src 'self'; object-src 'none'; base-uri 'none'; "
            + "frame-ancestors 'none'";
        context.Response.Headers.CacheControl = "no-store";
        await next(context);
    }
}
