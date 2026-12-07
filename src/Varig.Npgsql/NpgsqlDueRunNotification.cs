using System.Runtime.CompilerServices;
using Varig.EntityFrameworkCore;

namespace Varig.Npgsql;

internal sealed class NpgsqlDueRunNotification : IDueRunNotification
{
    public FormattableString CreateCommand() => FormattableStringFactory.Create($"NOTIFY {NpgsqlDueRunChannel.Name}");
}
