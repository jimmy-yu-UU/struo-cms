using SqlSugar;

namespace Struo.Infrastructure.Persistence;

/// <summary>
/// Makes a cancelled token surface as <see cref="OperationCanceledException"/> on SQL Server, where
/// SqlSugar wraps the cancelled connection open in a <see cref="SqlSugarException"/>.
/// <see cref="DatabaseErrorAop"/> applies it from its <c>Aop.OnError</c>. See
/// <c>docs/ai/decisions/sqlserver-cancellation-surfaces-as-sqlsugar-exception.md</c>.
/// </summary>
internal static class CancellationAop
{
    // The cancellation to throw in place of `error`, or null when the error is an ordinary failure.
    internal static OperationCanceledException? Translate(Exception error, CancellationToken? token)
    {
        if (token is { IsCancellationRequested: true } cancelled)
            return new OperationCanceledException(error.Message, error, cancelled);
        if (error.InnerException is OperationCanceledException inner)
            return new OperationCanceledException(error.Message, error, inner.CancellationToken);
        return null;
    }

    // True when the token is cancelled or the error wraps an OperationCanceledException at any depth.
    internal static bool IsCancellation(Exception error, CancellationToken? token)
    {
        if (token is { IsCancellationRequested: true }) return true;
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is OperationCanceledException) return true;
        }
        return false;
    }
}
