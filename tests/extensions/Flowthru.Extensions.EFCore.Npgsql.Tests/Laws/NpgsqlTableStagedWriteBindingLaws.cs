using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>
/// Runs <see cref="IStagedWriteBindingLaws{T}"/> against
/// <see cref="NpgsqlTableBinding{TRow, TContext}"/> on PostgreSQL, a fresh
/// database per test.
/// </summary>
[LawsSubject(typeof(NpgsqlTableBinding<,>))]
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlTableStagedWriteBindingLaws
  : IStagedWriteBindingLaws<IEnumerable<TransferRecord>>
{
  private StagingServer _server = null!;
  private ServiceProvider? _services;

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  [SetUp]
  public async Task CreateDatabase()
  {
    var factory = await _server.CreateDatabaseAsync();
    _services = new ServiceCollection().AddSingleton(factory).BuildServiceProvider();
  }

  [TearDown]
  public void DisposeServices() => _services?.Dispose();

  protected override BindingContext Context =>
    new BindingContext(services: _services).ForItem("Records");

  protected override IBinding<IEnumerable<TransferRecord>> CreateBinding() =>
    Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b => b.Using<TransferDbContext>().NpgsqlTable())
      .Binding!;

  protected override IEnumerable<TransferRecord> Stored { get; } =
    [
      new()
      {
        Id = 1,
        Name = "stored",
        Amount = 1.5,
        Active = true,
      },
    ];

  protected override IEnumerable<TransferRecord> Staged { get; } =
    [
      new()
      {
        Id = 2,
        Name = "staged",
        Amount = 2.25,
        Active = false,
      },
      new()
      {
        Id = 3,
        Name = "also staged",
        Amount = -4,
        Active = true,
      },
    ];
}
