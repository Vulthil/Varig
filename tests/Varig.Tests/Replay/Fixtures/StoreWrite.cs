using Varig.Storage;

namespace Varig.Tests.Replay.Fixtures;

internal sealed record StoreWrite(string Description, JournalEntry? Entry);
