namespace Varig.Tests.Runtime.Fixtures;

internal static class HangGuard
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public static Task<T> WithinHangGuard<T>(this ValueTask<T> task) =>
        task.AsTask().WaitAsync(Timeout, TestContext.Current.CancellationToken);

    public static Task WithinHangGuard(this Task task) =>
        task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
}
