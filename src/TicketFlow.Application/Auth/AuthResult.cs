namespace TicketFlow.Application.Auth;

/// <summary>
/// A tiny "result" type: either it succeeded (with an optional value),
/// or it failed with a list of error messages. Returning this instead of
/// throwing exceptions makes expected failures (bad password, duplicate email)
/// easy for the controller to turn into 400/401 responses.
/// </summary>
public sealed class AuthResult<T>
{
    private AuthResult(bool succeeded, T? value, IReadOnlyList<string> errors)
    {
        Succeeded = succeeded;
        Value = value;
        Errors = errors;
    }

    public bool Succeeded { get; }

    /// <summary>The value on success; null when it failed.</summary>
    public T? Value { get; }

    /// <summary>Human-readable error messages when it failed; empty on success.</summary>
    public IReadOnlyList<string> Errors { get; }

    public static AuthResult<T> Success(T value) => new(true, value, Array.Empty<string>());

    public static AuthResult<T> Failure(IEnumerable<string> errors) => new(false, default, errors.ToList());

    public static AuthResult<T> Failure(string error) => Failure(new[] { error });
}
