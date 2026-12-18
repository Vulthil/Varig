using Varig.Storage;

namespace Varig.Runtime;

internal sealed record ParkRequest(DateTimeOffset? WakeAt, IReadOnlyList<EventWait> Waits, bool WakeOnCancel);
