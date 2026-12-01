using FluentValidation.Results;

namespace TicketFlow.Application.Common;

/// <summary>
/// What kind of failure happened. The API maps each one to an HTTP status code
/// (Validation=400, Unauthorized=401, Forbidden=403, NotFound=404, Conflict=409,
/// Unavailable=503).
/// </summary>
public enum ErrorType
{
    None = 0,
    Validation,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,

    /// <summary>A required outside service (e.g. payments) isn't configured or isn't answering.</summary>
    Unavailable
}

/// <summary>
/// A tiny "result" type: either it succeeded (with a value), or it failed with
/// an ErrorType and a list of messages. Returning this instead of throwing
/// exceptions makes expected failures (bad password, duplicate email) easy for
/// controllers to turn into the right HTTP response.
/// </summary>
public sealed class Result<T>
{
    private static readonly IReadOnlyDictionary<string, string[]> NoFieldErrors =
        new Dictionary<string, string[]>();

    private Result(bool succeeded, T? value, ErrorType errorType, IReadOnlyList<string> errors,
        IReadOnlyDictionary<string, string[]> fieldErrors)
    {
        Succeeded = succeeded;
        Value = value;
        ErrorType = errorType;
        Errors = errors;
        FieldErrors = fieldErrors;
    }

    public bool Succeeded { get; }

    /// <summary>The value on success; default/null when it failed.</summary>
    public T? Value { get; }

    /// <summary>The kind of failure; None on success.</summary>
    public ErrorType ErrorType { get; }

    /// <summary>Human-readable error messages when it failed; empty on success.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>
    /// Validation errors grouped by field name (e.g. "Title" -> ["Title is required."]).
    /// The API returns these in the "errors" object of a 400 ValidationProblem.
    /// </summary>
    public IReadOnlyDictionary<string, string[]> FieldErrors { get; }

    public static Result<T> Success(T value) =>
        new(true, value, ErrorType.None, Array.Empty<string>(), NoFieldErrors);

    public static Result<T> Failure(ErrorType errorType, IEnumerable<string> errors) =>
        new(false, default, errorType, errors.ToList(), NoFieldErrors);

    public static Result<T> Failure(ErrorType errorType, string error) => Failure(errorType, new[] { error });

    /// <summary>A validation failure for one specific field.</summary>
    public static Result<T> FieldError(string field, string message) =>
        new(false, default, ErrorType.Validation, new[] { message },
            new Dictionary<string, string[]> { [field] = new[] { message } });

    /// <summary>Converts a failed FluentValidation result into a validation Result.</summary>
    public static Result<T> Invalid(ValidationResult validation)
    {
        var fieldErrors = validation.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

        return new(false, default, ErrorType.Validation,
            validation.Errors.Select(e => e.ErrorMessage).ToList(), fieldErrors);
    }
}
