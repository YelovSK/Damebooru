using Damebooru.Core.Results;

namespace Damebooru.Tests;

internal static class ResultAssert
{
    public static T Success<T>(Result<T> result) where T : notnull
    {
        Assert.True(result.IsSuccess(out var value, out var error), error.Message);
        return value!;
    }

    public static Ok Success(Result result)
    {
        if (result is Error error)
        {
            Assert.Fail(error.Message);
        }

        return new Ok();
    }

    public static Error Failure<T>(Result<T> result) where T : notnull
    {
        Assert.False(result.IsSuccess(out _, out var error));
        return error;
    }
}
