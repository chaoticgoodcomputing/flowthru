using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>
/// An in-place transfer between two PostgreSQL tables honors the target's
/// checks on the staged import: the binary <c>COPY</c> runs inside a
/// transaction, the checks read the imported rows inside it, and the import
/// commits only if they pass.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlInPlaceTransferTests
{
  private StagingServer _server = null!;
  private IDbContextFactory<TransferDbContext> _source = null!;
  private IDbContextFactory<TransferDbContext> _target = null!;

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  [SetUp]
  public async Task SetUp()
  {
    _source = await _server.CreateDatabaseAsync();
    _target = await _server.CreateDatabaseAsync();
  }

  public sealed class PromotionCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TransferRecord>> Staging =>
      Declare(
        Item.Of<IEnumerable<TransferRecord>>("Staging")
          .BulkExportable()
          .Bind(b => b.Using<TransferDbContext>().NpgsqlTable())
      );

    // Auto: a written, lossless table is judged before its write.
    public IItem<IEnumerable<TransferRecord>> Production =>
      Declare(
        Item.Of<IEnumerable<TransferRecord>>("Production")
          .BulkImportable()
          .Check(
            condition: r => r.RowCount().MustBeLessOrEqualTo(2),
            label: "production should hold at most two rows"
          )
          .Bind(b => b.Using<TransferDbContext>().NpgsqlTable())
      );
  }

  private static PromotionCatalog CatalogOver(IDbContextFactory<TransferDbContext> factory)
  {
    var services = new ServiceCollection();
    services.AddSingleton(factory);
    services.AddFlowthru(b => b.RegisterCatalog<PromotionCatalog>());
    return services.BuildServiceProvider().GetRequiredService<PromotionCatalog>();
  }

  private async Task<FlowResult> PromoteAsync()
  {
    var source = CatalogOver(_source).Staging;
    var target = CatalogOver(_target).Production;
    return await FlowBuilder
      .CreateFlow("promote", p => p.AddBulkTransfer(source.InPlace(), target.InPlace()))
      .RunAsync();
  }

  private static async Task SeedAsync(
    IDbContextFactory<TransferDbContext> factory,
    int from,
    int count
  )
  {
    await using var db = factory.CreateDbContext();
    db.Records.AddRange(NpgsqlRawCopyTransferTests.MakeRows(from, count));
    await db.SaveChangesAsync();
  }

  private static async Task<int[]> IdsAsync(IDbContextFactory<TransferDbContext> factory)
  {
    await using var db = factory.CreateDbContext();
    return await db.Records.AsNoTracking().OrderBy(r => r.Id).Select(r => r.Id).ToArrayAsync();
  }

  [Test]
  public async Task AnImportThatFailsTheTargetsChecks_IsRolledBack()
  {
    await SeedAsync(_source, 1, 3);
    await SeedAsync(_target, 100, 1);

    var result = await PromoteAsync();

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var cause = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
    Assert.That(cause.Timing, Is.EqualTo(CheckAt.BeforeWrite));
    Assert.That(await IdsAsync(_target), Is.EqualTo(new[] { 100 }), "The replace was rolled back.");
  }

  [Test]
  public async Task AnImportThatPassesTheTargetsChecks_IsCommitted()
  {
    await SeedAsync(_source, 1, 2);
    await SeedAsync(_target, 100, 1);

    var result = await PromoteAsync();

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(await IdsAsync(_target), Is.EqualTo(new[] { 1, 2 }));
  }
}
