using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// Runs <see cref="IFlowResourceProviderLaws"/> against the provider
/// <c>UseEphemeralDatabase&lt;TContext&gt;</c> registers, over a SQLite file.
/// </summary>
[TestFixture]
public class EphemeralResourceProviderLaws : IFlowResourceProviderLaws
{
  private readonly List<ServiceProvider> _hosts = [];
  private string _dbPath = null!;

  protected override bool HasResource => true;

  [SetUp]
  public void ChooseDatabase() =>
    _dbPath = Path.Combine(Path.GetTempPath(), $"flowthru-ephemeral-laws-{Guid.NewGuid():N}.db");

  [TearDown]
  public async Task DisposeHosts()
  {
    foreach (var host in _hosts)
      await host.DisposeAsync();
    _hosts.Clear();
    if (File.Exists(_dbPath))
      File.Delete(_dbPath);
  }

  protected override IFlowResourceProvider CreateProvider()
  {
    var services = new ServiceCollection();
    services.AddDbContextFactory<TestDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
    services.AddFlowthru(b => b.UseEphemeralDatabase<TestDbContext>(_dbPath));
    var host = services.BuildServiceProvider();
    _hosts.Add(host);
    return host.GetServices<IFlowResourceProvider>().Single();
  }
}
