using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.PreFlight.EFCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Flowthru.Extensions.EFCore.Tests.Deployment;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>The environments the catalogs below run in.</summary>
public abstract record Deployment : IClosedEnvironment
{
  private Deployment() { }

  public sealed record Development : Deployment;

  public sealed record Staging : Deployment;

  public sealed record Production : Deployment;
}

/// <summary>A context no host below registers: only a non-selected arm names it.</summary>
public sealed class ProductionDbContext(DbContextOptions<ProductionDbContext> options)
  : DbContext(options)
{
  public DbSet<TestEntity> Items => Set<TestEntity>();
}

/// <summary>
/// Every environment's EF Core binding of an item declares the same bulk save,
/// or none (FTEF3003): pre-flight evaluates every environment's binding, not
/// only the selected one's, with no I/O and no services.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class BulkSaveEnvironmentTests
{
  /// <summary>A catalog whose flow copies its Items into its Copy.</summary>
  public interface ICopyCatalog
  {
    IItem<IEnumerable<TestEntity>> Items { get; }

    IItem<IEnumerable<TestEntity>> Copy { get; }
  }

  /// <summary>The same bulk save in every environment, tuned differently.</summary>
  public sealed class AgreeingCatalog : CatalogAbstract<Deployment>, ICopyCatalog
  {
    public IItem<IEnumerable<TestEntity>> Copy => Declare(Item.Of<IEnumerable<TestEntity>>("Copy"));

    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(
            (env, b) =>
              env switch
              {
                Development => b.Using<TestDbContext>().EFCoreTable().WithBulkSave(BulkSave.Insert),
                Staging or Production => b.Using<ProductionDbContext>()
                  .EFCoreQuery()
                  .WithBulkSave(BulkSave.Insert, new BulkSaveOptions { BatchSize = 50_000 }),
              }
          )
      );
  }

  /// <summary>A different bulk save in Production, from a context the host doesn't register.</summary>
  public sealed class DisagreeingCatalog : CatalogAbstract<Deployment>, ICopyCatalog
  {
    public IItem<IEnumerable<TestEntity>> Copy => Declare(Item.Of<IEnumerable<TestEntity>>("Copy"));

    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(
            (env, b) =>
              env switch
              {
                Development => b.Using<TestDbContext>().EFCoreTable(),
                Staging => b.Using<TestDbContext>().EFCoreTable(),
                Production => b.Using<ProductionDbContext>()
                  .EFCoreTable()
                  .WithBulkSave(BulkSave.InsertOrUpdate),
              }
          )
      );
  }

  /// <summary>Two table bindings that each declare a bulk save, a different one.</summary>
  public sealed class DifferentModesCatalog : CatalogAbstract<Deployment>, ICopyCatalog
  {
    public IItem<IEnumerable<TestEntity>> Copy => Declare(Item.Of<IEnumerable<TestEntity>>("Copy"));

    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(
            (env, b) =>
              env switch
              {
                Development or Staging => b.Using<TestDbContext>()
                  .EFCoreTable()
                  .WithBulkSave(BulkSave.Insert),
                Production => b.Using<ProductionDbContext>()
                  .EFCoreTable()
                  .WithBulkSave(BulkSave.TruncateAndInsert),
              }
          )
      );
  }

  /// <summary>Memory in Development, a bulk save on the database elsewhere.</summary>
  public sealed class MixedMediaCatalog : CatalogAbstract<Deployment>, ICopyCatalog
  {
    public IItem<IEnumerable<TestEntity>> Copy => Declare(Item.Of<IEnumerable<TestEntity>>("Copy"));

    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(
            (env, b) =>
              env switch
              {
                Development => b.Memory(),
                Staging or Production => b.Using<ProductionDbContext>()
                  .EFCoreTable()
                  .WithBulkSave(BulkSave.TruncateAndInsert),
              }
          )
      );
  }

  /// <summary>One binding for every environment.</summary>
  public sealed class SingleBindingCatalog : CatalogAbstract<Deployment>, ICopyCatalog
  {
    public IItem<IEnumerable<TestEntity>> Copy => Declare(Item.Of<IEnumerable<TestEntity>>("Copy"));

    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithBulkSave(BulkSave.Insert))
      );
  }

  /// <summary>A single-environment catalog.</summary>
  public sealed class PlainCatalog : CatalogAbstract, ICopyCatalog
  {
    public IItem<IEnumerable<TestEntity>> Copy => Declare(Item.Of<IEnumerable<TestEntity>>("Copy"));

    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithBulkSave(BulkSave.Insert))
      );
  }

  private string _dbPath = null!;
  private IDbContextFactory<TestDbContext> _factory = null!;

  [SetUp]
  public void SetUp() => (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();

  [TearDown]
  public void TearDown()
  {
    SqliteConnection.ClearAllPools();
    File.Delete(_dbPath);
  }

  // Builds the host's plan (hermetic: nothing is opened) and returns its
  // pre-flight errors.
  private IReadOnlyList<PreFlightError> Errors<TCatalog>(string? environment = "Development")
    where TCatalog : CatalogAbstract, ICopyCatalog, new()
  {
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ =>
      {
        var catalog = new TCatalog();
        if (environment is not null)
          ((IEnvironmentCatalog)catalog).SelectEnvironment(environment);
        return catalog;
      });
      b.RegisterFlow<TCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<IEnumerable<TestEntity>, IEnumerable<TestEntity>>(
                "copy",
                rows => rows,
                c.Items,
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

  private static EFCorePreFlightError.BulkSaveVariesByEnvironment? Varies(
    IReadOnlyList<PreFlightError> errors
  ) =>
    errors
      .OfType<PreFlightError.External>()
      .Select(e => e.Cause)
      .OfType<EFCorePreFlightError.BulkSaveVariesByEnvironment>()
      .SingleOrDefault();

  [Test]
  public void ArmsThatAgree_Pass_WhateverTheirOptions()
  {
    Assert.That(Errors<AgreeingCatalog>(), Is.Empty);
  }

  [Test]
  public void ArmsThatDisagree_FailWithFTEF3003_NamingEachEnvironmentAndItsSave()
  {
    var errors = Errors<DisagreeingCatalog>();

    var error = Varies(errors);
    Assert.That(error, Is.Not.Null, () => string.Join("\n", errors.Select(e => e.Message)));
    Assert.That(error!.DiagnosticCode, Is.EqualTo("FTEF3003"));
    Assert.That(error.ItemLabel, Is.EqualTo("Items"));
    Assert.That(
      error.Saves,
      Is.EqualTo(
        new KeyValuePair<string, BulkSave?>[]
        {
          new("Development", null),
          new("Staging", null),
          new("Production", BulkSave.InsertOrUpdate),
        }
      )
    );
    Assert.That(
      error.Message,
      Does.Contain("Item 'Items'")
        .And.Contain("Development: none")
        .And.Contain("Staging: none")
        .And.Contain("Production: BulkSave.InsertOrUpdate")
    );
  }

  [Test]
  public void TwoTableArms_WithDifferentBulkSaves_Fail()
  {
    var error = Varies(Errors<DifferentModesCatalog>());

    Assert.That(error, Is.Not.Null);
    Assert.That(
      error!.Saves.Select(s => s.Value),
      Is.EqualTo(new BulkSave?[] { BulkSave.Insert, BulkSave.Insert, BulkSave.TruncateAndInsert })
    );
  }

  [TestCase("Development")]
  [TestCase("Staging")]
  public void ArmsThatDisagree_FailInEveryEnvironment(string environment)
  {
    // Production's context isn't registered: its arm is judged as a
    // description, never built.
    Assert.That(Varies(Errors<DisagreeingCatalog>(environment)), Is.Not.Null);
  }

  [Test]
  public void AnEFCoreArm_BesideAnArmOnAnotherMedium_Passes()
  {
    Assert.That(Errors<MixedMediaCatalog>(), Is.Empty);
  }

  [Test]
  public void OneBindingForEveryEnvironment_Passes()
  {
    Assert.That(Errors<SingleBindingCatalog>(), Is.Empty);
  }

  [Test]
  public void ASingleEnvironmentCatalog_IsUnaffected()
  {
    Assert.That(Errors<PlainCatalog>(environment: null), Is.Empty);
  }
}
