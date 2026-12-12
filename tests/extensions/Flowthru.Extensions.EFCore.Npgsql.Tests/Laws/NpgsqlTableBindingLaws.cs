using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="NpgsqlTableBinding{TRow, TContext}"/>,
/// a store that fills both halves, including its streaming batch size option.
/// </summary>
[LawsSubject(typeof(NpgsqlTableBinding<,>))]
[TestFixture]
public class NpgsqlTableBindingLaws : IBindingLaws<IEnumerable<TransferRecord>>
{
  private const string OfflineConnectionString =
    "Host=offline.invalid;Database=flowthru;Username=flowthru;Password=unused";

  private readonly NpgsqlLawStores _stores = new();

  [OneTimeTearDown]
  public async Task StopStores() => await _stores.DisposeAsync();

  [TearDown]
  public void ReleaseConnections() => NpgsqlLawStores.Release();

  protected override IBinding<IEnumerable<TransferRecord>> CreateBinding() =>
    Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b => b.Using<TransferDbContext>().NpgsqlTable())
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      ["AllowEmpty"] = "true",
      [NpgsqlTableBinding<TransferRecord, TransferDbContext>.StreamingBatchSizeKey] = "123",
    };

  /// <summary>A host whose context factory names a server that isn't there: building the adapter does no I/O.</summary>
  protected override BindingContext Context =>
    new BindingContext(
      services: new ServiceCollection()
        .AddDbContextFactory<TransferDbContext>(o => o.UseNpgsql(OfflineConnectionString))
        .BuildServiceProvider()
    ).ForItem("Records");

  /// <summary>A fresh database on the test server; Inconclusive without one.</summary>
  protected override async Task<BindingContext> RoundTripContextAsync()
  {
    if (_stores.Server is null)
      await _stores.StartAsync();
    return await _stores.ContextAsync();
  }

  protected override IEnumerable<IEnumerable<TransferRecord>> SampleValues() =>
    [NpgsqlLawStores.Sample, NpgsqlLawStores.Other];

  /// <summary>A table's rows come back in no particular order.</summary>
  protected override void AssertSameValue(
    IEnumerable<TransferRecord> expected,
    IEnumerable<TransferRecord> actual
  ) => Assert.That(actual, Is.EquivalentTo(expected));
}

/// <summary>
/// Runs <see cref="INativePublishBindingLaws"/> against
/// <see cref="NpgsqlTableBinding{TRow, TContext}"/>, over a host whose server
/// is never reached: building the publish is zero-I/O.
/// </summary>
[LawsSubject(typeof(NpgsqlTableBinding<,>))]
[TestFixture]
public class NpgsqlTableNativePublishBindingLaws : INativePublishBindingLaws
{
  private const string OfflineConnectionString =
    "Host=offline.invalid;Database=flowthru;Username=flowthru;Password=unused";

  protected override INativePublishBinding CreateBinding() =>
    (INativePublishBinding)NpgsqlLawStores.Table();

  protected override BindingContext Context =>
    new BindingContext(
      services: new ServiceCollection()
        .AddDbContextFactory<TransferDbContext>(o => o.UseNpgsql(OfflineConnectionString))
        .BuildServiceProvider()
    ).ForItem("Published");
}
