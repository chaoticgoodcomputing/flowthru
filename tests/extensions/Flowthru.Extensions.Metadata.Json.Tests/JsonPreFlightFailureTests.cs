using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Hosting;
using Microsoft.Extensions.DependencyInjection;
using SysIO = System.IO;

namespace Flowthru.Extensions.Metadata.Json.Tests;

/// <summary>
/// A run that fails pre-flight still writes its JSON run file, carrying the
/// pre-flight errors and the check results pre-flight recorded.
/// </summary>
[TestFixture]
[Category("Metadata.Json")]
[NonParallelizable]
public class JsonPreFlightFailureTests
{
  public sealed record Company(string Id, decimal Rating) : IStructuredSerializable;

  public sealed class Catalog(string input, string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(
        Item.Of<IEnumerable<Company>>("Companies")
          .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
          .Bind(b => b.Json().AtPath(input))
      );

    public IItem<IEnumerable<Company>> Copy =>
      Declare(Item.Of<IEnumerable<Company>>("Copy").Bind(b => b.Json().AtPath(output)));
  }

  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = SysIO.Path.Combine(
      SysIO.Path.GetTempPath(),
      $"flowthru-json-preflight-{Guid.NewGuid():N}"
    );
    SysIO.Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (SysIO.Directory.Exists(_root))
      SysIO.Directory.Delete(_root, recursive: true);
  }

  [Test]
  public async Task AFailedPreFlight_WritesTheRunFile_WithTheErrorsAndCheckResults()
  {
    var input = SysIO.Path.Combine(_root, "companies.json");
    SysIO.File.WriteAllText(input, """[{"Id":"C1","Rating":-1}]""");
    var metadata = SysIO.Path.Combine(_root, "metadata");
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new Catalog(input, SysIO.Path.Combine(_root, "copy.json")));
      b.RegisterFlow<Catalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep("copy", (IEnumerable<Company> r) => r, c.Companies, c.Copy)
          )
      );
      b.ConfigureMetadata(m =>
        m.AddJsonMetadata(opt => opt.WithOutputDirectory(metadata).WithRunFilenameTemplate("run"))
      );
    });
    using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.HasFailures, Is.True);
    var runFile = SysIO.Path.Combine(metadata, "run.json");
    Assert.That(SysIO.File.Exists(runFile), Is.True, "the run file is written");
    using var document = JsonDocument.Parse(SysIO.File.ReadAllText(runFile));
    var run = document.RootElement.GetProperty("result");
    Assert.That(run.GetProperty("success").GetBoolean(), Is.False);
    var failure = run.GetProperty("stepResults").EnumerateArray().First();
    Assert.That(failure.GetProperty("stepLabel").GetString(), Does.StartWith("preflight:"));
    Assert.That(
      failure.GetProperty("failureMessage").GetString(),
      Does.Contain("rating should not be negative")
    );
    var companies = document
      .RootElement.GetProperty("dag")
      .GetProperty("catalogItems")
      .EnumerateArray()
      .Single(i => i.GetProperty("label").GetString() == "Companies");
    var check = companies
      .GetProperty("checks")
      .EnumerateArray()
      .Single(c => c.GetProperty("label").GetString() == "rating should not be negative");
    Assert.That(check.GetProperty("outcome").GetString(), Is.EqualTo("failed"));
  }

  public abstract record Stage : IClosedEnvironment
  {
    private Stage() { }

    public sealed record Development : Stage;
  }

  public sealed class StageCatalog : CatalogAbstract<Stage>
  {
    public IItem<int> Seed => Declare(Item.Of<int>("Seed").Bind(b => b.Memory()));

    public IItem<int> Result => Declare(Item.Of<int>("Result").Bind(b => b.Memory()));
  }

  private JsonElement ReadRun(string metadata)
  {
    var runFile = SysIO.Path.Combine(metadata, "run.json");
    Assert.That(SysIO.File.Exists(runFile), Is.True, "the run file is written");
    using var document = JsonDocument.Parse(SysIO.File.ReadAllText(runFile));
    return document.RootElement.GetProperty("result").Clone();
  }

  [Test]
  public async Task AnUnknownEnvironment_WritesTheRunFile()
  {
    var metadata = SysIO.Path.Combine(_root, "metadata");
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<StageCatalog>().SelectEnvironment("Prod");
      b.RegisterFlow<StageCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<int, int>("double", x => x * 2, c.Seed, c.Result)
          )
      );
      b.ConfigureMetadata(m =>
        m.AddJsonMetadata(opt => opt.WithOutputDirectory(metadata).WithRunFilenameTemplate("run"))
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.HasFailures, Is.True);
    var run = ReadRun(metadata);
    Assert.That(run.GetProperty("success").GetBoolean(), Is.False);
    var failure = run.GetProperty("stepResults").EnumerateArray().Single();
    Assert.That(
      failure.GetProperty("stepLabel").GetString(),
      Does.StartWith("preflight:environment:")
    );
    Assert.That(failure.GetProperty("failureMessage").GetString(), Does.Contain("Prod"));
  }

  [Test]
  public async Task AnInvalidMergedFlow_WritesTheRunFile()
  {
    var metadata = SysIO.Path.Combine(_root, "metadata");
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new Catalog(
        SysIO.Path.Combine(_root, "companies.json"),
        SysIO.Path.Combine(_root, "copy.json")
      ));
      // Two flows produce Copy: a duplicate producer.
      foreach (var label in new[] { "first", "second" })
        b.RegisterFlow<Catalog>(
          label,
          c =>
            FlowBuilder.CreateFlow(
              label,
              p => p.AddStep($"copy-{label}", (IEnumerable<Company> r) => r, c.Companies, c.Copy)
            )
        );
      b.ConfigureMetadata(m =>
        m.AddJsonMetadata(opt => opt.WithOutputDirectory(metadata).WithRunFilenameTemplate("run"))
      );
    });
    using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.HasFailures, Is.True);
    var run = ReadRun(metadata);
    Assert.That(run.GetProperty("success").GetBoolean(), Is.False);
    Assert.That(
      run.GetProperty("stepResults")
        .EnumerateArray()
        .Select(r => r.GetProperty("stepLabel").GetString()),
      Has.Some.StartWith("preflight:dag:")
    );
  }
}
