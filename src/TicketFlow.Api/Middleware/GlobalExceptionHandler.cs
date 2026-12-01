using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.Api.Middleware;

/// <summary>
/// Catches any unhandled exception thrown while processing a request.
/// It logs the full error on the server, but sends the client only a safe,
/// generic ProblemDetails response (no stack trace or internal details).
/// Registered in Program.cs with AddExceptionHandler + UseExceptionHandler.
/// </summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;
    private readonly IProblemDetailsService _problemDetailsService;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, IProblemDetailsService problemDetailsService)
    {
        _logger = logger;
        _problemDetailsService = problemDetailsService;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ProblemDetails problem;

        if (exception is InvalidStateException)
        {
            // A business rule was broken (e.g. approving an already-approved request).
            // This is the client's mistake, not a server bug: return 409 with the message.
            _logger.LogWarning("Invalid state for {Method} {Path}: {Message}",
                httpContext.Request.Method, httpContext.Request.Path, exception.Message);

            problem = new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Conflict",
                Detail = exception.Message,
                Instance = httpContext.Request.Path
            };
        }
        else
        {
            // Full details (including stack trace) go to the server log only.
            _logger.LogError(exception, "Unhandled exception for {Method} {Path}",
                httpContext.Request.Method, httpContext.Request.Path);

            // Standard RFC 7807 "problem+json" body the client receives.
            problem = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "An unexpected error occurred.",
                Detail = "Please try again later.",
                Instance = httpContext.Request.Path
            };
        }

        httpContext.Response.StatusCode = problem.Status!.Value;
        problem.Extensions["traceId"] = httpContext.TraceIdentifier;

        // Returning true tells ASP.NET Core the exception has been handled.
        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception
        });
    }
}
