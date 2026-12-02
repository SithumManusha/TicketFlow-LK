using Serilog.Context;

namespace TicketFlow.Api.Middleware;

/// <summary>
/// Adds the logged-in user's id (JWT "sub") to EVERY log line written while this
/// request runs, as the property "UserId". So when something goes wrong you can
/// search the logs for one user's requests. Must run after UseAuthentication.
/// (The request id is added automatically by ASP.NET Core as "RequestId".)
/// </summary>
public sealed class UserLogContextMiddleware
{
    private readonly RequestDelegate _next;

    public UserLogContextMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var userId = context.User.FindFirst("sub")?.Value ?? "anonymous";
        using (LogContext.PushProperty("UserId", userId))
        {
            await _next(context);
        }
    }
}
