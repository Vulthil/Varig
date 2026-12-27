using System.Text.Json;

namespace Varig.Runtime;

// A wait for any of several events journals the event with its name, because a replay finds the event's type by the
// name. Parked runs read their journal again, perhaps one that an older Varig wrote, so the format never changes
// between versions of Varig.
internal static class NamedEventJson
{
    private const string NameProperty = "$varig.event";
    private const string PayloadProperty = "payload";
    private const string Prefix = $$"""{"{{NameProperty}}":""";

    public static string Write(string eventName, string payload) =>
        $$"""{{Prefix}}{{JsonSerializer.Serialize(eventName)}},"{{PayloadProperty}}":{{payload}}}""";

    public static bool IsNamedEvent(string json) => json.StartsWith(Prefix, StringComparison.Ordinal);

    public static (string EventName, string Payload) Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        return (
            document.RootElement.GetProperty(NameProperty).GetString()!,
            document.RootElement.GetProperty(PayloadProperty).GetRawText());
    }
}
