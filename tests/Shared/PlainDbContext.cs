using Microsoft.EntityFrameworkCore;

namespace Varig.Shared;

internal sealed class PlainDbContext(DbContextOptions<PlainDbContext> options) : DbContext(options);
