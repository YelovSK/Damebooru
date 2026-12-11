using System.Diagnostics.CodeAnalysis;

namespace Damebooru.Core.Results;

public enum OperationError
{
    NotFound,
    InvalidInput,
    Conflict,
    ServiceUnavailable
}

public readonly record struct Error(OperationError Kind, string Message)
{
    public static Error NotFound(string message) => new(OperationError.NotFound, message);
    public static Error InvalidInput(string message) => new(OperationError.InvalidInput, message);
    public static Error Conflict(string message) => new(OperationError.Conflict, message);
    public static Error ServiceUnavailable(string message) => new(OperationError.ServiceUnavailable, message);
}

public readonly record struct Ok;

public union Result(Ok, Error);

public union Result<T>(T, Error) where T : notnull
{
    public bool IsSuccess([MaybeNullWhen(false)] out T value, out Error error)
    {
        if (Value is T success)
        {
            value = success;
            error = default;
            return true;
        }

        value = default;
        error = (Error)Value!;
        return false;
    }
}
