using Damebooru.Core.Results;

namespace Damebooru.Server.Extensions;

public static class ResultExtensions
{
    public static IResult ToHttpResult(this Result result, Func<IResult>? onSuccess = null)
        => result switch
        {
            Ok => onSuccess?.Invoke() ?? Results.NoContent(),
            Error error => error.ToErrorResult()
        };

    public static IResult ToHttpResult<T>(this Result<T> result, Func<T, IResult>? onSuccess = null)
        where T : notnull
        => result switch
        {
            T value => onSuccess?.Invoke(value) ?? Results.Ok(value),
            Error error => error.ToErrorResult()
        };

    public static async Task<IResult> ToHttpResult(this Task<Result> resultTask, Func<IResult>? onSuccess = null)
        => (await resultTask).ToHttpResult(onSuccess);

    public static async Task<IResult> ToHttpResult<T>(this Task<Result<T>> resultTask, Func<T, IResult>? onSuccess = null)
        where T : notnull
        => (await resultTask).ToHttpResult(onSuccess);

    public static IResult ToErrorResult(this Error error)
        => error.Kind switch
        {
            OperationError.NotFound => Results.NotFound(error.Message),
            OperationError.InvalidInput => Results.BadRequest(error.Message),
            OperationError.Conflict => Results.Conflict(error.Message),
            OperationError.ServiceUnavailable => Results.Json(error.Message, statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => throw new ArgumentOutOfRangeException(nameof(error), error.Kind, null)
        };
}
