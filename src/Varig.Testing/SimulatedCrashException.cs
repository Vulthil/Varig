namespace Varig.Testing;

/// <summary>
/// Thrown by <see cref="InMemoryWorkflowStore"/> at a crash point that <see cref="InMemoryWorkflowStore.SimulateCrash"/>
/// set. The engine treats it like any store failure: it stops the execution, and the run resumes from its journal.
/// </summary>
public sealed class SimulatedCrashException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="SimulatedCrashException"/> class.</summary>
    public SimulatedCrashException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SimulatedCrashException"/> class with a message.</summary>
    /// <param name="message">The message that describes the crash.</param>
    public SimulatedCrashException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SimulatedCrashException"/> class with a message and a cause.</summary>
    /// <param name="message">The message that describes the crash.</param>
    /// <param name="innerException">The exception that caused the crash.</param>
    public SimulatedCrashException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
