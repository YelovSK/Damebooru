using Damebooru.Core.Results;
using Microsoft.AspNetCore.Mvc;

namespace Damebooru.Server.Extensions;

public static class ControllerResultExtensions
{
    public static IActionResult ToHttpResult(this Result result, Func<IActionResult>? onSuccess = null)
        => result switch
        {
            Ok => onSuccess?.Invoke() ?? new NoContentResult(),
            Error error => ToErrorResult(error)
        };

    public static IActionResult ToHttpResult<T>(this Result<T> result, Func<T, IActionResult>? onSuccess = null)
        where T : notnull
        => result switch
        {
            T value => onSuccess?.Invoke(value) ?? new OkObjectResult(value),
            Error error => ToErrorResult(error)
        };

    public static async Task<IActionResult> ToHttpResult(this Task<Result> resultTask, Func<IActionResult>? onSuccess = null)
        => (await resultTask).ToHttpResult(onSuccess);

    public static async Task<IActionResult> ToHttpResult<T>(this Task<Result<T>> resultTask, Func<T, IActionResult>? onSuccess = null)
        where T : notnull
        => (await resultTask).ToHttpResult(onSuccess);

    public static IActionResult ToErrorResult(this Error error)
        => error.Kind switch
        {
            OperationError.NotFound => new NotFoundObjectResult(error.Message),
            OperationError.InvalidInput => new BadRequestObjectResult(error.Message),
            OperationError.Conflict => new ConflictObjectResult(error.Message),
            OperationError.ServiceUnavailable => new ObjectResult(error.Message)
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            },
            _ => throw new ArgumentOutOfRangeException(nameof(error), error.Kind, null)
        };
}
