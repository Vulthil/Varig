namespace Varig.Tests.Runtime.Fixtures;

internal sealed class SideEffects
{
    public List<string> Calls { get; } = [];

    public void Record(string call) => Calls.Add(call);

    public int Count(string call) => Calls.Count(recorded => recorded == call);
}
