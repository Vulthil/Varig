namespace Varig.Tests.Runtime.Fixtures;

internal sealed record TwoChildrenInput(bool ChildrenWaitForConfirmation, TimeSpan DelayBeforeWait);
