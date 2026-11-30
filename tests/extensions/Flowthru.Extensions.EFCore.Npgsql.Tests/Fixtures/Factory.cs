using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;

/// <summary>A context factory over fixed options.</summary>
internal sealed class Factory<TContext>(
  DbContextOptions<TContext> options,
  Func<DbContextOptions<TContext>, TContext> create
) : IDbContextFactory<TContext>
  where TContext : DbContext
{
  public TContext CreateDbContext() => create(options);
}
