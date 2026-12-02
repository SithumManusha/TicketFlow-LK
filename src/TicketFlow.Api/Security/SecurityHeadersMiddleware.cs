namespace TicketFlow.Api.Security;

/// <summary>
/// Adds HTTP response headers that tell browsers to be stricter. They cost nothing
/// and close whole classes of attacks:
///  - X-Content-Type-Options: nosniff  -> the browser must trust our Content-Type
///    (an uploaded "image" can't be run as a script).
///  - X-Frame-Options: DENY            -> our pages can't be shown inside someone
///    else's &lt;iframe&gt; (click-jacking).
///  - Referrer-Policy: no-referrer     -> URLs (which may contain ids/tokens) aren't
///    leaked to other sites.
///  - Content-Security-Policy          -> this is a JSON API: nothing it returns should
///    load scripts, styles or frames. Swagger UI and the Hangfire dashboard are real
///    web pages (Development only), so they get a policy that allows their own files.
/// </summary>
public sealed class SecurityHeadersMiddleware
{
    private const string ApiPolicy = "default-src 'none'; frame-ancestors 'none'";
    private const string UiPolicy =
        "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'";

    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext context)
    {
        // OnStarting: set the headers just before the response is sent, so they're
        // added even when a later middleware (e.g. static files) writes the response.
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";

            var path = context.Request.Path;
            var isUi = path.StartsWithSegments("/swagger") || path.StartsWithSegments("/hangfire");
            headers.ContentSecurityPolicy = isUi ? UiPolicy : ApiPolicy;
            return Task.CompletedTask;
        });

        return _next(context);
    }
}
