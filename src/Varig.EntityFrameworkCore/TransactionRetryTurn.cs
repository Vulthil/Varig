using System.Security.Cryptography;

namespace Varig.EntityFrameworkCore;

// PostgreSQL finds the conflicts of serializable transactions per index page, so transactions of different runs conflict
// too, and many that run again at the same moment abort each other again and again. The retries of one instance
// therefore run one at a time.
internal sealed class TransactionRetryTurn : IDisposable
{
    private const int RetriesWithoutPause = 2;
    private const int FirstPauseInMilliseconds = 10;
    private const int LongestPauseInMilliseconds = 100;

    private readonly SemaphoreSlim _turn = new(1, 1);

    public async Task<T> RunAsync<T>(int retry, Func<Task<T>> transaction, CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // The instances that share the database do not know each other's turns. A random pause that grows moves
            // their retries apart.
            if (retry > RetriesWithoutPause)
            {
                await Task.Delay(RandomPause(retry - RetriesWithoutPause), cancellationToken).ConfigureAwait(false);
            }

            return await transaction().ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    }

    public void Dispose() => _turn.Dispose();

    private static TimeSpan RandomPause(int pause)
    {
        var longest = Math.Min(FirstPauseInMilliseconds * Math.Pow(2, pause - 1), LongestPauseInMilliseconds);
        return TimeSpan.FromMilliseconds(RandomNumberGenerator.GetInt32((int)longest + 1));
    }
}
