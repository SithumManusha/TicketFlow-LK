namespace TicketFlow.Application.Common;

/// <summary>
/// What kind of failure happened. The API maps each one to an HTTP status code
/// (Validation=400, Unauthorized=401, Forbidden=403, NotFound=404, Conflict=409).
/// </summary>
public enum ErrorType
{
    None = 0,
    Validation,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict
}

/// <summary>
/// A tiny "result" type: either it succeeded (with a value), or it failed with
/// an ErrorType and a list of messages. Returning this instead of throwing
/// exceptions makes expected failures (bad password, duplicate email) easy for
/// controllers to turn into the right HTTP response.
/// </summary>
public sealed class Result<T>
{
    private Result(bool succeeded, T? value, ErrorType errorType, IReadOnlyList<string> errors)
    {
        Succeeded = succeeded;
        Value = value;
        ErrorType = errorType;
        Errors = errors;
    }

    public bool Succeeded { get; }

    /// <summary>The value on success; default/null when it failed.</summary>
    public T? Value { get; }

    /// <summary>The kind of failure; None on success.</summary>
    public ErrorType ErrorType { get; }

    /// <summary>Human-readable error messages when it failed; empty on success.</summary>
    public IReadOnlyList<string> Errors { get; }

    public static Result<T> Success(T value) => new(true, value, ErrorType.None, Array.Empty<string>());

    public static Result<T> Failure(ErrorType errorType, IEnumerable<string> errors) =>
        new(false, default, errorType, errors.ToList());

    public static Result<T> Failure(ErrorType errorType, string error) => Failure(errorType, new[] { error });
}
