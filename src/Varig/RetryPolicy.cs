namespace Varig;

/// <summary>How the engine retries a step that throws.</summary>
/// <remarks>
/// Create a policy with <see cref="Exponential"/>, <see cref="Fixed"/>, or <see cref="None"/>, and adjust it with a
/// <see langword="with"/> expression, such as <c>RetryPolicy.Exponential(5) with { ShouldRetry = IsTransient }</c>.
/// The engine waits between attempts durably: a long delay parks the run instead of holding it in memory.
/// </remarks>
public sealed record RetryPolicy
{
    private RetryPolicy()
    {
    }

    /// <summary>Gets a policy that runs a step once and never retries it.</summary>
    /// <value>A policy with one attempt.</value>
    public static RetryPolicy None { get; } = new();

    /// <summary>Gets the most attempts a step gets, the first one included.</summary>
    /// <value>At least 1.</value>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public int MaxAttempts
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        }
    } = 1;

    /// <summary>Gets the delay after the first failed attempt.</summary>
    /// <value>Zero or more.</value>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public TimeSpan InitialDelay
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            field = value;
        }
    }

    /// <summary>Gets the factor each delay is multiplied by to give the next one.</summary>
    /// <value>At least 1; 1 gives the same delay before every retry.</value>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1, or not a finite number.</exception>
    public double BackoffMultiplier
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            if (!double.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The backoff multiplier must be a finite number.");
            }

            field = value;
        }
    } = 1;

    /// <summary>Gets the longest delay between two attempts.</summary>
    /// <value>Zero or more. A growing delay stops at this value.</value>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public TimeSpan MaxDelay
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            field = value;
        }
    }

    /// <summary>Gets the test that decides whether an exception is worth a retry.</summary>
    /// <value>
    /// A function that returns <see langword="false"/> for an exception that fails the step at once, such as a
    /// declined payment; <see langword="null"/> retries every exception.
    /// </value>
    public Func<Exception, bool>? ShouldRetry { get; init; }

    /// <summary>Creates a policy whose delay doubles (by default) after each failed attempt.</summary>
    /// <param name="maxAttempts">The most attempts, the first one included.</param>
    /// <param name="initialDelay">The delay after the first failed attempt; 1 second when <see langword="null"/>.</param>
    /// <param name="backoffMultiplier">The factor each delay is multiplied by to give the next one.</param>
    /// <param name="maxDelay">The longest delay; 10 minutes when <see langword="null"/>.</param>
    /// <returns>The policy.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An argument is outside the range its property allows.</exception>
    public static RetryPolicy Exponential(
        int maxAttempts,
        TimeSpan? initialDelay = null,
        double backoffMultiplier = 2,
        TimeSpan? maxDelay = null) =>
        new()
        {
            MaxAttempts = maxAttempts,
            InitialDelay = initialDelay ?? TimeSpan.FromSeconds(1),
            BackoffMultiplier = backoffMultiplier,
            MaxDelay = maxDelay ?? TimeSpan.FromMinutes(10),
        };

    /// <summary>Creates a policy with the same delay before every retry.</summary>
    /// <param name="maxAttempts">The most attempts, the first one included.</param>
    /// <param name="delay">The delay after each failed attempt.</param>
    /// <returns>The policy.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An argument is outside the range its property allows.</exception>
    public static RetryPolicy Fixed(int maxAttempts, TimeSpan delay) =>
        new()
        {
            MaxAttempts = maxAttempts,
            InitialDelay = delay,
            BackoffMultiplier = 1,
            MaxDelay = delay,
        };

    /// <summary>Decides whether a failed attempt gets a retry, and how long to wait before it.</summary>
    /// <param name="failedAttempt">The number of the attempt that failed, starting at 1.</param>
    /// <param name="exception">The exception the attempt threw.</param>
    /// <returns>
    /// The delay before the next attempt, or <see langword="null"/> when the step fails: the attempts are used up, or
    /// <see cref="ShouldRetry"/> rejects the exception.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="failedAttempt"/> is less than 1.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public TimeSpan? GetRetryDelay(int failedAttempt, Exception exception)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failedAttempt, 1);
        ArgumentNullException.ThrowIfNull(exception);

        if (failedAttempt >= MaxAttempts || ShouldRetry?.Invoke(exception) == false)
        {
            return null;
        }

        // Computed in double ticks so a large attempt number saturates at MaxDelay instead of overflowing a TimeSpan.
        var delayTicks = InitialDelay.Ticks * Math.Pow(BackoffMultiplier, failedAttempt - 1);
        return delayTicks >= MaxDelay.Ticks ? MaxDelay : TimeSpan.FromTicks((long)delayTicks);
    }
}
