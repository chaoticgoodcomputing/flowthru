using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.PreFlight.EFCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Flowthru.Extensions.EFCore.Npgsql.Tests.Tier;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>The environments the catalogs below run in.</summary>
public abstract record Tier : IClosedEnvironment
{
  private Tier() { }

  public sealed record Development : Tier;

  public sealed record Production : Tier;
}

/// <summary>
/// An Npgsql table can't declare a bulk save, so it has no opinion on one
/// (FTEF3003): an item may bulk-save through <c>EFCoreTable()</c> in one
/// environment and write an Npgsql table in another. Nothing here opens a
/// connection.
/// </summary>
[TestFixture]
public class NpgsqlBulkSaveEnvironmentTests
{
  private const string OfflineConnectionString =
    "Host=localhost;Port=1;Database=flowthru_offline;Username=nobody;Password=nothing";

  /// <summary>A catalog whose flow copies its Records into its Copy.</summary>
  public interface ICopyCatalog
  {
    IItem<IEnumerable<TransferRecord>> Records { get; }

    IItem<IEnumerable<TransferRecord>> Copy { get; }
  }

  /// <summary>A bulk-saving table in Development, an Npgsql table in Production.</summary>
  public sealed class BulkThenNpgsqlCatalog : CatalogAbstract<Tier>, ICopyCatalog
  {
    public IItem<IEnumerable<TransferRecord>> Copy =>
      Declare(Item.Of<IEnumerable<TransferRecord>>("Copy"));

    public IItem<IEnumerable<TransferRecord>> Records =>
      Declare(
        Item.Of<IEnumerable<TransferRecord>>("Records")
          .Bind(
            (env, b) =>
              env switch
              {
                Development => b.Using<TransferDbContext>()
                  .EFCoreTable()
                  .WithBulkSave(BulkSave.Insert),
                Production => b.Using<TransferDbContext>().NpgsqlTable(),
              }
          )
      );
  }

  // Builds the host's plan (hermetic: nothing is opened) and returns its
  // pre-flight errors.
  private static IReadOnlyList<PreFlightError> Errors<TCatalog>(string environment)
    where TCatalog : CatalogAbstract, ICopyCatalog, new()
  {
    var services = new ServiceCollection();
    services.AddDbContextFactory<TransferDbContext>(o => o.UseNpgsql(OfflineConnectionString));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ =>
      {
        var catalog = new TCatalog();
        ((IEnvironmentCatalog)catalog).SelectEnvironment(environment);
        return catalog;
      });
      b.RegisterFlow<TCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<IEnumerable<TransferRecord>, IEnumerable<TransferRecord>>(
                "copy",
                rows => rows,
                c.Records,
                c.Copy
              )
          )
      );
    });
    using var sp = services.BuildServiceProvider();
    try
    {
      _ = sp.GetRequiredService<IFlowthruService>().ResolveCheckTimings();
      return [];
    }
    catch (PreFlightFailedException failed)
    {
      return failed.Errors;
    }
  }

  [TestCase("Development")]
  [TestCase("Production")]
  public void ABulkSavingTable_AndAnNpgsqlTable_Pass(string environment)
  {
    var errors = Errors<BulkThenNpgsqlCatalog>(environment);

    Assert.That(
      errors
        .OfType<PreFlightError.External>()
        .Select(e => e.Cause)
        .OfType<EFCorePreFlightError.BulkSaveVariesByEnvironment>(),
      Is.Empty
    );
    Assert.That(errors, Is.Empty, () => string.Join("\n", errors.Select(e => e.Message)));
  }

  [Test]
  public void AnNpgsqlTable_ReportsNoEnvironmentInvariant()
  {
    var binding = Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b => b.Using<TransferDbContext>().NpgsqlTable())
      .Binding!;

    Assert.That(binding, Is.Not.InstanceOf<IEnvironmentInvariantBinding>());
  }
}
