using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Cli.Tests;

/// <summary>
/// <c>flowthru migrate</c>: shows the plan by default, writes it with
/// <c>--apply</c>, and migrates one catalog or, with <c>--all</c>, every
/// catalog in the project.
/// </summary>
[TestFixture]
[NonParallelizable]
public class MigrateCommandTests
{
  public sealed record Row(string Id) : IStructuredSerializable;

  public sealed class AlphaCatalog(string dir) : CatalogAbstract
  {
    public IItem<IEnumerable<Row>> Mid =>
      Declare(
        Item.Of<IEnumerable<Row>>("Mid").Bind(b => b.Json().AtPath(Path.Combine(dir, "mid.json")))
      );
  }

  public sealed class BetaCatalog(string dir) : CatalogAbstract
  {
    public IItem<IEnumerable<Row>> Other =>
      Declare(
        Item.Of<IEnumerable<Row>>("Other")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "other.json")))
      );
  }

  private const string V3Manifest = """
    {
      "SchemaVersion": 3,
      "Steps": {},
      "Items": {
        "Mid": {
          "Value": "F1",
          "RecordedAt": "2026-12-01T00:00:00+00:00",
          "Invalid": {
            "CheckId": "rating",
            "CheckLabel": "rating should not be negative",
            "Detail": "1 row failed",
            "RecordedAt": "2026-12-01T00:00:00+00:00"
          }
        }
      }
    }
    """;

  private string _dir = null!;
  private StringWriter _out = null!;
  private StringWriter _err = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-migrate-cli-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    _out = new StringWriter();
    _err = new StringWriter();
    Console.SetOut(_out);
    Console.SetError(_err);
    File.WriteAllText(PathOf("cache.json"), V3Manifest);
  }

  [TearDown]
  public void TearDown()
  {
    _out.Dispose();
    _err.Dispose();
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  private string PathOf(string name) => Path.Combine(_dir, name);

  private Task<int> Migrate(bool twoCatalogs, params string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      services =>
        services.AddFlowthru(b =>
        {
          b.RegisterCatalog(_ => new AlphaCatalog(_dir));
          if (twoCatalogs)
            b.RegisterCatalog(_ => new BetaCatalog(_dir));
          b.UseCacheStorage(_ =>
            ItemFactory.Singleton.Json<CacheManifest>("flowthru.cache", PathOf("cache.json"))
          );
          b.UseRecordedMetadataStorage(_ =>
            ItemFactory.Singleton.Json<RecordedMetadata>(
              "flowthru.metadata",
              PathOf("metadata.json")
            )
          );
        })
    );

  [Test]
  public void Migrate_ParsesAsItsOwnCommand()
  {
    var parsed = ArgumentParser.Parse(
      new[] { "migrate", "--apply", "--catalog", "Alpha,Beta", "--catalog", "Gamma" }
    );

    Assert.That(parsed.Migrate, Is.True);
    Assert.That(parsed.ApplyMigration, Is.True);
    Assert.That(parsed.MigrateCatalogs, Is.EqualTo(new[] { "Alpha", "Beta", "Gamma" }));
    Assert.That(parsed.MigrateAllCatalogs, Is.False);
    Assert.That(ArgumentParser.Parse(new[] { "migrate", "--all" }).MigrateAllCatalogs, Is.True);
  }

  [Test]
  public void ApplyAndCatalog_AreOnlyForMigrate()
  {
    Assert.Throws<ArgumentException>(() => ArgumentParser.Parse(new[] { "--apply" }));
    Assert.Throws<ArgumentException>(() => ArgumentParser.Parse(new[] { "--catalog", "A" }));
    Assert.Throws<ArgumentException>(
      () => ArgumentParser.Parse(new[] { "migrate", "--all", "--catalog", "A" })
    );
  }

  [Test]
  public async Task Migrate_ShowsThePlan_AndWritesNothing()
  {
    var exit = await Migrate(twoCatalogs: false, "migrate");

    Assert.That(exit, Is.EqualTo(0), _err.ToString());
    var output = _out.ToString();
    Assert.That(output, Does.Contain(PathOf("metadata.json")));
    Assert.That(output, Does.Contain($"3 → {CacheManifestSchema.CurrentVersion}"));
    Assert.That(output, Does.Contain("Mid"));
    Assert.That(output, Does.Contain("--apply"));
    Assert.That(File.ReadAllText(PathOf("cache.json")), Is.EqualTo(V3Manifest));
    Assert.That(File.Exists(PathOf("metadata.json")), Is.False);
  }

  [Test]
  public async Task MigrateApply_WritesThePlan_AndASecondRunHasNothingToDo()
  {
    var exit = await Migrate(twoCatalogs: false, "migrate", "--apply");

    Assert.That(exit, Is.EqualTo(0), _err.ToString());
    Assert.That(File.ReadAllText(PathOf("metadata.json")), Does.Contain("Mid"));
    Assert.That(File.ReadAllText(PathOf("cache.json")), Does.Not.Contain("\"Invalid\""));

    _out.GetStringBuilder().Clear();
    Assert.That(await Migrate(twoCatalogs: false, "migrate", "--apply"), Is.EqualTo(0));
    Assert.That(_out.ToString(), Does.Contain("Nothing to migrate"));
  }

  [Test]
  public async Task WithSeveralCatalogs_MigrateNeedsACatalogOrAll()
  {
    var exit = await Migrate(twoCatalogs: true, "migrate");

    Assert.That(exit, Is.EqualTo(2));
    Assert.That(_err.ToString(), Does.Contain("AlphaCatalog").And.Contain("BetaCatalog"));
    Assert.That(_err.ToString(), Does.Contain("--all"));
  }

  [Test]
  public async Task WithSeveralCatalogs_MigrateAll_MigratesTheProject()
  {
    var exit = await Migrate(twoCatalogs: true, "migrate", "--all", "--apply");

    Assert.That(exit, Is.EqualTo(0), _err.ToString());
    Assert.That(File.ReadAllText(PathOf("metadata.json")), Does.Contain("Mid"));
  }

  [Test]
  public async Task ABlockedDocument_ExitsOne_AndNamesWhy()
  {
    File.WriteAllText(PathOf("metadata.json"), """{ "SchemaVersion": 99, "InvalidItems": {} }""");

    var exit = await Migrate(twoCatalogs: false, "migrate", "--apply");

    Assert.That(exit, Is.EqualTo(1));
    Assert.That(_out.ToString() + _err.ToString(), Does.Contain("newer"));
    Assert.That(File.ReadAllText(PathOf("cache.json")), Is.EqualTo(V3Manifest));
  }
}
