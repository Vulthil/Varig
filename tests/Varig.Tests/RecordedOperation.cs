namespace Varig.Tests;

internal sealed record RecordedOperation(string Kind, string Name, RetryPolicy? RetryPolicy = null);
