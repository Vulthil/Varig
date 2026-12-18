namespace Varig.Tests.Runtime.Fixtures;

// An activity listener hears every test in the process, and makes StartAsync store a trace in each run it starts, so the
// tests that listen run alone, and the others compare runs without traces.
[CollectionDefinition(nameof(ActivityListenerCollection), DisableParallelization = true)]
public sealed class ActivityListenerCollection;
