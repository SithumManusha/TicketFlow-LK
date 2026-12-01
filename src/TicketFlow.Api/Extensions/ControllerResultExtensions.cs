using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using TicketFlow.Application.Common;

namespace TicketFlow.Api.Extensions;

/// <summary>
/// Small helpers shared by controllers so each action stays short.
/// </summary>
public static class ControllerResultExtensions
{
    /// <summary>
    /// Turns a failed Result into the matching HTTP error response:
    /// Validation -> 400 ValidationProblem, others -> ProblemDetails with 401/403/404/409.
    /// </summary>
    public static IActionResult Failure<T>(this ControllerBase controller, Result<T> result)
    {
        if (result.ErrorType == ErrorType.Validation)
        {
            if (result.FieldErrors.Count > 0)
            {
                // Field-level errors (from FluentValidation): {"errors": {"Title": ["..."]}}
                foreach (var (field, messages) in result.FieldErrors)
                {
                    foreach (var message in messages)
                    {
                        controller.ModelState.AddModelError(field, message);
                    }
                }
            }
            else
            {
                // General errors (e.g. from Identity) go under one "Errors" key.
                foreach (var error in result.Errors)
                {
                    controller.ModelState.AddModelError("Errors", error);
                }
            }

            return controller.ValidationProblem(controller.ModelState);
        }

        var (status, title) = result.ErrorType switch
        {
            ErrorType.Unauthorized => (StatusCodes.Status401Unauthorized, "Unauthorized"),
            ErrorType.Forbidden => (StatusCodes.Status403Forbidden, "Forbidden"),
            ErrorType.NotFound => (StatusCodes.Status404NotFound, "Not Found"),
            ErrorType.Conflict => (StatusCodes.Status409Conflict, "Conflict"),
            ErrorType.Unavailable => (StatusCodes.Status503ServiceUnavailable, "Service Unavailable"),
            _ => (StatusCodes.Status400BadRequest, "Bad Request")
        };

        return controller.Problem(statusCode: status, title: title, detail: string.Join(" ", result.Errors));
    }

    /// <summary>
    /// Reads the logged-in user's id from the JWT "sub" claim.
    /// Only call this from actions protected by [Authorize].
    /// </summary>
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue("sub")
            ?? throw new InvalidOperationException("The access token has no 'sub' claim."));
}
