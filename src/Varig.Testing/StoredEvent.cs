using Varig.Storage;

namespace Varig.Testing;

internal sealed record StoredEvent(WorkflowEvent Event, long NewestRunNumber);
