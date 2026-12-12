namespace Varig.Tests.Runtime.Fixtures;

internal sealed record ChildRequest(string Key, bool Fails = false, bool WaitsForConfirmation = false);
