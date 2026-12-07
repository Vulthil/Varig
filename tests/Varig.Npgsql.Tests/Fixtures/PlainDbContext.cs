using Microsoft.EntityFrameworkCore;

namespace Varig.Npgsql.Tests.Fixtures;

internal sealed class PlainDbContext(DbContextOptions<PlainDbContext> options) : DbContext(options);
