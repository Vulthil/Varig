using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Varig;

/// <summary>Durable operations named by an enum member, and deterministic identifiers, for an <see cref="IWorkflowContext"/>.</summary>
/// <remarks>
/// An enum member names an operation by the member's name, such as <c>Charge</c> for <c>OnboardingStep.Charge</c>:
/// reordering or renumbering the enum leaves parked runs intact, renaming the member does not. Two enums with a
/// member of the same name give the same operation name.
/// </remarks>
public static class WorkflowContextExtensions
{
    /// <summary>Runs a step named by an enum member that returns a result.</summary>
    /// <typeparam name="TResult">The step's result. It is serialized and journaled.</typeparam>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that names the step.</param>
    /// <param name="action">The step's work.</param>
    /// <param name="retryPolicy">How to retry the step when it throws; <see langword="null"/> uses the engine's default.</param>
    /// <returns>The step's result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <seealso cref="IWorkflowContext.StepAsync{TResult}(string, Func{StepContext, Task{TResult}}, RetryPolicy?)"/>
    public static Task<TResult> StepAsync<TResult>(
        this IWorkflowContext context,
        Enum name,
        Func<StepContext, Task<TResult>> action,
        RetryPolicy? retryPolicy)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.StepAsync(GetName(name), action, retryPolicy);
    }

    /// <summary>Runs a step named by an enum member that returns a result, with the engine's default retry policy.</summary>
    /// <typeparam name="TResult">The step's result. It is serialized and journaled.</typeparam>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that names the step.</param>
    /// <param name="action">The step's work.</param>
    /// <returns>The step's result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <seealso cref="IWorkflowContext.StepAsync{TResult}(string, Func{StepContext, Task{TResult}})"/>
    public static Task<TResult> StepAsync<TResult>(
        this IWorkflowContext context,
        Enum name,
        Func<StepContext, Task<TResult>> action)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.StepAsync(GetName(name), action, retryPolicy: null);
    }

    /// <summary>Runs a step named by an enum member that returns no result.</summary>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that names the step.</param>
    /// <param name="action">The step's work.</param>
    /// <param name="retryPolicy">How to retry the step when it throws; <see langword="null"/> uses the engine's default.</param>
    /// <returns>A task that completes when the step has completed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <seealso cref="IWorkflowContext.StepAsync(string, Func{StepContext, Task}, RetryPolicy?)"/>
    public static Task StepAsync(
        this IWorkflowContext context,
        Enum name,
        Func<StepContext, Task> action,
        RetryPolicy? retryPolicy)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.StepAsync(GetName(name), action, retryPolicy);
    }

    /// <summary>Runs a step named by an enum member that returns no result, with the engine's default retry policy.</summary>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that names the step.</param>
    /// <param name="action">The step's work.</param>
    /// <returns>A task that completes when the step has completed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <seealso cref="IWorkflowContext.StepAsync(string, Func{StepContext, Task})"/>
    public static Task StepAsync(this IWorkflowContext context, Enum name, Func<StepContext, Task> action)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.StepAsync(GetName(name), action, retryPolicy: null);
    }

    /// <summary>Parks the run until the duration has passed, on a timer named by an enum member.</summary>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that names the timer.</param>
    /// <param name="duration">How long to wait, counted from the first time the run reaches the timer.</param>
    /// <returns>A task that completes when the timer is due.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <seealso cref="IWorkflowContext.SleepAsync(string, TimeSpan)"/>
    public static Task SleepAsync(this IWorkflowContext context, Enum name, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.SleepAsync(GetName(name), duration);
    }

    /// <summary>Parks the run until a matching event arrives, on a wait named by an enum member.</summary>
    /// <typeparam name="TEvent">The event's type.</typeparam>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that names the wait.</param>
    /// <param name="correlationKey">The key that matches the event to this wait.</param>
    /// <param name="timeout">How long to wait, counted from the first time the run reaches the wait.</param>
    /// <returns>The event, or <see langword="null"/> when the timeout passed first.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <seealso cref="IWorkflowContext.WaitForEventAsync{TEvent}(string, string, TimeSpan)"/>
    public static Task<TEvent?> WaitForEventAsync<TEvent>(
        this IWorkflowContext context,
        Enum name,
        string correlationKey,
        TimeSpan timeout)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.WaitForEventAsync<TEvent>(GetName(name), correlationKey, timeout);
    }

    /// <summary>Parks the run until any one of the expected events arrives, on a wait named by an enum member.</summary>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that names the wait.</param>
    /// <param name="events">The events to wait for, each made with <see cref="ExpectedEvent.Of{TEvent}(string)"/>.</param>
    /// <param name="timeout">How long to wait, counted from the first time the run reaches the wait.</param>
    /// <returns>The event, as an instance of its own type, or <see langword="null"/> when the timeout passed first.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <seealso cref="IWorkflowContext.WaitForAnyEventAsync(string, IReadOnlyList{ExpectedEvent}, TimeSpan)"/>
    public static Task<object?> WaitForAnyEventAsync(
        this IWorkflowContext context,
        Enum name,
        IReadOnlyList<ExpectedEvent> events,
        TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.WaitForAnyEventAsync(GetName(name), events, timeout);
    }

    /// <summary>Starts a child workflow run named by an enum member, without waiting for its result.</summary>
    /// <typeparam name="TWorkflow">The child's workflow class.</typeparam>
    /// <typeparam name="TResult">The child workflow's result type.</typeparam>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that names the child.</param>
    /// <param name="input">The child's input.</param>
    /// <returns>The child run.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <seealso cref="IWorkflowContext.StartChildAsync{TWorkflow, TResult}(string, object)"/>
    public static Task<ChildWorkflow<TResult>> StartChildAsync<TWorkflow, TResult>(
        this IWorkflowContext context,
        Enum name,
        object input)
        where TWorkflow : Workflow
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.StartChildAsync<TWorkflow, TResult>(GetName(name), input);
    }

    /// <summary>Starts a child workflow run named by an enum member and parks until it finishes.</summary>
    /// <typeparam name="TWorkflow">The child's workflow class.</typeparam>
    /// <typeparam name="TResult">The child workflow's result type.</typeparam>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that names the child.</param>
    /// <param name="input">The child's input.</param>
    /// <returns>The child's result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <seealso cref="IWorkflowContext.RunChildAsync{TWorkflow, TResult}(string, object)"/>
    public static Task<TResult> RunChildAsync<TWorkflow, TResult>(this IWorkflowContext context, Enum name, object input)
        where TWorkflow : Workflow
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.RunChildAsync<TWorkflow, TResult>(GetName(name), input);
    }

    /// <summary>Sends a message named by an enum member through the outbox.</summary>
    /// <typeparam name="TMessage">The message type, registered with <see cref="VarigBuilder.AddMessage{TMessage}()"/>.</typeparam>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that names the send.</param>
    /// <param name="message">The message.</param>
    /// <returns>A task that completes when the message is in the outbox.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <seealso cref="IWorkflowContext.SendAsync{TMessage}(string, TMessage)"/>
    public static Task SendAsync<TMessage>(this IWorkflowContext context, Enum name, TMessage message)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.SendAsync(GetName(name), message);
    }

    /// <summary>Creates a GUID that is the same on every replay of the run.</summary>
    /// <param name="context">The run's context.</param>
    /// <param name="name">
    /// What the GUID is for, such as <c>"invoice-id"</c>. The same name gives the same GUID within a run; another
    /// name or another run gives another GUID.
    /// </param>
    /// <returns>A version 8 (custom) GUID derived from the workflow id and <paramref name="name"/> with SHA-256.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The GUID depends only on the workflow id and the name, never on the order of the calls, so adding code before
    /// the call leaves the GUIDs of parked runs unchanged.
    /// </remarks>
    public static Guid NewGuid(this IWorkflowContext context, string name)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(name);
        return CreateDeterministicGuid("varig.guid.v1", context.WorkflowId, name);
    }

    /// <summary>Creates a GUID named by an enum member that is the same on every replay of the run.</summary>
    /// <param name="context">The run's context.</param>
    /// <param name="name">The enum member that says what the GUID is for.</param>
    /// <returns>The same GUID as <see cref="NewGuid(IWorkflowContext, string)"/> with the member's name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    public static Guid NewGuid(this IWorkflowContext context, Enum name)
    {
        ArgumentNullException.ThrowIfNull(context);
        return CreateDeterministicGuid("varig.guid.v1", context.WorkflowId, GetName(name));
    }

    // A store compares the id of a second delivery with the id it stored for the first, perhaps from an older Varig, so
    // the derivation never changes between versions of Varig.
    internal static Guid CreateReceivedEventId(string eventName, string messageId) =>
        CreateDeterministicGuid("varig.event.v1", eventName, messageId);

    internal static string GetName(Enum name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Enum.GetName(name.GetType(), name)
            ?? throw new ArgumentException(
                $"{name.GetType().Name} has no member with the value {name:D}, so it cannot name a durable operation.",
                nameof(name));
    }

    private static Guid CreateDeterministicGuid(string purpose, string first, string second)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendLengthPrefixed(hash, purpose);
        AppendLengthPrefixed(hash, first);
        AppendLengthPrefixed(hash, second);

        Span<byte> digest = stackalloc byte[32];
        hash.GetHashAndReset(digest);

        var bytes = digest[..16];
        bytes[6] = (byte)(bytes[6] & 0x0F | 0x80);
        bytes[8] = (byte)(bytes[8] & 0x3F | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    // Length prefixes keep the hash input unambiguous: ("ab", "c") and ("a", "bc") must give different GUIDs.
    private static void AppendLengthPrefixed(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
        hash.AppendData(length);
        hash.AppendData(bytes);
    }
}
