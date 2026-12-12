using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Cli.Tests;

/// <summary>
/// <c>flowthru clean</c>: shows each owned table and namespace it would drop,
/// drops them with <c>--apply</c>, never drops one Flowthru doesn't own, and
/// <c>clean adopt</c> records ownership without dropping anything.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CleanCommandTests
{
  public sealed record Row(string Id) : IStructuredSerializable;

  public sealed class WarehouseCatalog(string dir, FakeSchemaServer server)
    : CatalogAbstract("Warehouse")
  {
    public IItem<IEnumerable<Row>> In =>
      Declare(
        Item.Of<IEnumerable<Row>>("In").Bind(b => b.Json().AtPath(Path.Combine(dir, "in.json")))
      );

    public IItem<IEnumerable<Row>> Out =>
      Declare(
        Item.Of<IEnumerable<Row>>("Out")
          .Bind(_ => new FakeSchemaBinding<IEnumerable<Row>>(server, "analytics", "out"))
      );

    public IItem<IEnumerable<Row>> Shared =>
      Declare(
        Item.Of<IEnumerable<Row>>("Shared")
          .Bind(_ => new FakeSchemaBinding<IEnumerable<Row>>(server, "public", "shared"))
      );
  }

  private string _dir = null!;
  private FakeSchemaServer _server = null!;
  private StringWriter _out = null!;
  private StringWriter _err = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-clean-cli-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    File.WriteAllText(Path.Combine(_dir, "in.json"), """[{"Id":"A"}]""");
    _server = new FakeSchemaServer();
    _server.Create("public");
    _out = new StringWriter();
    _err = new StringWriter();
    Console.SetOut(_out);
    Console.SetError(_err);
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

  private Task<int> Cli(params string[] args) =>
    FlowthruCli.RunStandaloneAsync(
      args,
      services =>
        services.AddFlowthru(b =>
        {
          b.RegisterCatalog(_ => new WarehouseCatalog(_dir, _server));
          b.RegisterFlow<WarehouseCatalog>(
            "main",
            c =>
              FlowBuilder.CreateFlow(
                "main",
                p =>
                {
                  p.AddStep("copy", (IEnumerable<Row> r) => r, c.In, c.Out, codeVersion: null);
                  p.AddStep("share", (IEnumerable<Row> r) => r, c.In, c.Shared, codeVersion: null);
                }
              )
          );
          b.UseCacheStorage(c => c.Json().AtPath(Path.Combine(_dir, "cache.json")));
          b.UseRecordedMetadataStorage(m => m.Json().AtPath(Path.Combine(_dir, "metadata.json")));
        })
    );

  [Test]
  public void Clean_ParsesAsItsOwnCommand()
  {
    var parsed = ArgumentParser.Parse(new[] { "clean", "--apply", "--catalog", "A,B" });

    Assert.That(parsed.Clean, Is.True);
    Assert.That(parsed.ApplyClean, Is.True);
    Assert.That(parsed.CleanCatalogs, Is.EqualTo(new[] { "A", "B" }));
    Assert.That(parsed.Adopt, Is.False);
  }

  [Test]
  public void CleanAdopt_TakesItemLabels()
  {
    var parsed = ArgumentParser.Parse(new[] { "clean", "adopt", "Orders.Staging", "X,Y" });

    Assert.That(parsed.Clean, Is.True);
    Assert.That(parsed.Adopt, Is.True);
    Assert.That(parsed.AdoptItems, Is.EqualTo(new[] { "Orders.Staging", "X", "Y" }));
  }

  [TestCase("clean", "adopt")]
  [TestCase("clean", "adopt", "X", "--apply")]
  [TestCase("--apply")]
  public void Clean_RejectsMalformedArguments(params string[] args)
  {
    Assert.Throws<ArgumentException>(() => ArgumentParser.Parse(args));
  }

  [Test]
  public async Task Clean_ShowsEachTableAndSchemaItWouldDrop_AndDropsNothing()
  {
    Assert.That(await Cli(), Is.Zero, _err.ToString());
    _out.GetStringBuilder().Clear();

    var exit = await Cli("clean");

    var output = _out.ToString();
    Assert.That(exit, Is.Zero, _err.ToString());
    Assert.That(
      output,
      Does.Contain("⌫ drop table \"analytics\".\"out\" (Out): created for Out on ")
    );
    Assert.That(
      output,
      Does.Contain("⌫ drop table \"public\".\"shared\" (Shared): created for Shared")
    );
    Assert.That(output, Does.Contain("⌫ drop schema \"analytics\" (Out)"));
    Assert.That(output, Does.Contain("• keep schema \"public\" (Shared)"));
    Assert.That(output, Does.Contain("Run with --apply"));
    Assert.That(
      output.IndexOf("drop table", StringComparison.Ordinal),
      Is.LessThan(output.IndexOf("drop schema", StringComparison.Ordinal)),
      "Tables are listed, and dropped, before schemas."
    );
    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public", "analytics" }));
    Assert.That(_server.Tables.Keys, Is.EquivalentTo(new[] { "analytics.out", "public.shared" }));
  }

  [Test]
  public async Task Clean_ShowsWhyASchemaIsKept()
  {
    await Cli();
    _server.CreateTable("analytics", "audit");
    _out.GetStringBuilder().Clear();

    await Cli("clean");

    Assert.That(
      _out.ToString(),
      Does.Contain(
        "• keep schema \"analytics\" (Out): it still holds table \"analytics\".\"audit\""
      )
    );
  }

  [Test]
  public async Task CleanApply_WithARunOnlyFlag_IsAUsageError_AndDropsNothing()
  {
    await Cli();
    _out.GetStringBuilder().Clear();

    var exit = await Cli("clean", "--apply", "--dry-run");

    Assert.That(exit, Is.EqualTo(2));
    Assert.That(_err.ToString(), Does.Contain("--dry-run doesn't apply to `clean`"));
    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public", "analytics" }));
    Assert.That(_server.Tables, Has.Count.EqualTo(2));
  }

  [Test]
  public async Task CleanApply_DropsOnlyWhatFlowthruOwns()
  {
    await Cli();
    _out.GetStringBuilder().Clear();

    var exit = await Cli("clean", "--apply");

    Assert.That(exit, Is.Zero, _err.ToString());
    Assert.That(_out.ToString(), Does.Contain("⌫ dropped table \"public\".\"shared\""));
    Assert.That(_out.ToString(), Does.Contain("⌫ dropped schema \"analytics\""));
    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public" }));
    Assert.That(_server.Tables, Is.Empty);
  }

  [Test]
  public async Task CleanApply_KeepsATableNoRunCreated()
  {
    _server.CreateTable("public", "shared");
    await Cli();
    _out.GetStringBuilder().Clear();

    await Cli("clean", "--apply");

    Assert.That(_server.Tables.Keys, Is.EquivalentTo(new[] { "public.shared" }));
    Assert.That(_out.ToString(), Does.Not.Contain("table \"public\".\"shared\""));
  }

  [Test]
  public async Task ADryRun_CreatesNothing_SoCleanHasNothingToDrop()
  {
    await Cli("--dry-run");
    _out.GetStringBuilder().Clear();

    await Cli("clean", "--apply");

    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public" }));
    Assert.That(_out.ToString(), Does.Not.Contain("⌫"));
  }

  [Test]
  public async Task CleanAdopt_RecordsOwnership_AndDropsNothing()
  {
    var exit = await Cli("clean", "adopt", "Shared");

    Assert.That(exit, Is.Zero, _err.ToString());
    Assert.That(_out.ToString(), Does.Contain("✓ Shared (schema \"public\")"));
    Assert.That(_server.Namespaces.Keys, Does.Contain("public"));
    _out.GetStringBuilder().Clear();
    await Cli("clean");
    Assert.That(
      _out.ToString(),
      Does.Contain("⌫ drop schema \"public\" (Shared)"),
      "an adopted schema that is empty is dropped"
    );
  }

  [Test]
  public async Task CleanAdopt_OfAnUnknownItem_ExitsTwo()
  {
    Assert.That(await Cli("clean", "adopt", "Nope"), Is.EqualTo(2));
  }

  [Test]
  public async Task Clean_OfAnUnknownCatalog_ExitsTwo()
  {
    Assert.That(await Cli("clean", "--catalog", "Nope"), Is.EqualTo(2));
    Assert.That(_err.ToString(), Does.Contain("Warehouse"));
  }
}
