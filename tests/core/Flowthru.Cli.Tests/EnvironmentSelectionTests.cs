using Flowthru.Cli;
using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Cli.Tests;

/// <summary>A closed environment type for the CLI tests.</summary>
public abstract record Stage : IClosedEnvironment
{
  private Stage() { }

  public sealed record Development : Stage;

  public sealed record Staging : Stage;
}

/// <summary>
/// The CLI owns environment selection. It resolves <c>--env</c>
/// (then the environment variables, then <c>Development</c>) once and hands
/// the name to the host's configure callback, so <c>catalog list</c>, <c>catalog checks</c> and a run
/// name the same environment; an unknown name fails pre-flight (FT3012).
/// </summary>
[TestFixture]
[NonParallelizable]
public class EnvironmentSelectionTests
{
  public sealed class StageCatalog : CatalogAbstract<Stage>
  {
    public IItem<int> Seed =>
      Declare(
        Item.Of<int>("Seed")
          .Bind(
            (env, b) =>
              env switch
              {
                Stage.Development => b.Memory(),
                Stage.Staging => b.Memory(),
              }
          )
      );

    public IItem<int> Result => Declare(Item.Of<int>("Result").Bind(b => b.Memory()));
  }

  private bool _ran;
  private StringWriter _out = null!;
  private StringWriter _err = null!;

  [SetUp]
  public void Capture()
  {
    _ran = false;
    _out = new StringWriter();
    _err = new StringWriter();
    Console.SetOut(_out);
    Console.SetError(_err);
  }

  [TearDown]
  public void Release()
  {
    Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
    Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
    _out.Dispose();
    _err.Dispose();
  }

  private void Configure(IServiceCollection services, string environment) =>
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<StageCatalog>().SelectEnvironment(environment);
      b.RegisterFlow<StageCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<int, int>(
                "double",
                x =>
                {
                  _ran = true;
                  return x * 2;
                },
                c.Seed,
                c.Result
              )
          )
      );
    });

  [Test]
  public async Task TheConfigureCallback_ReceivesTheEnvFlag()
  {
    string? received = null;

    await FlowthruCli.RunStandaloneAsync(
      ["--list", "--env", "Staging"],
      (services, environment) =>
      {
        received = environment;
        Configure(services, environment);
      }
    );

    Assert.That(received, Is.EqualTo("Staging"));
  }

  [Test]
  public async Task WithoutTheEnvFlag_TheCallbackReceivesTheResolvedDefault()
  {
    string? received = null;

    await FlowthruCli.RunStandaloneAsync(
      ["--list"],
      (services, environment) =>
      {
        received = environment;
        Configure(services, environment);
      }
    );

    Assert.That(received, Is.EqualTo(FlowthruEnvironment.Resolve([])));
  }

  [Test]
  public async Task CatalogList_NamesTheEnvironmentTheHostSelected()
  {
    var exit = await FlowthruCli.RunStandaloneAsync(
      ["catalog", "list", "--env", "staging"],
      Configure
    );

    Assert.That(exit, Is.EqualTo(0), () => _err.ToString());
    Assert.That(_out.ToString(), Does.Contain("Catalog 'StageCatalog', environment Staging"));
  }

  [Test]
  public async Task CatalogChecks_NamesTheEnvironmentTheHostSelected()
  {
    var exit = await FlowthruCli.RunStandaloneAsync(
      ["catalog", "checks", "--env", "staging"],
      Configure
    );

    Assert.That(exit, Is.EqualTo(0), () => _err.ToString());
    Assert.That(_out.ToString(), Does.Contain("Check timings in environment 'staging'"));
  }

  [Test]
  public async Task AnUnknownEnvironment_FailsTheRunWithFT3012_AndRunsNothing()
  {
    var exit = await FlowthruCli.RunStandaloneAsync(["--env", "Prod"], Configure);

    Assert.That(exit, Is.EqualTo(1));
    Assert.That(_ran, Is.False);
    Assert.That(
      _err.ToString(),
      Does.Contain("FT3012").And.Contain("'Prod'").And.Contain("Development, Staging")
    );
  }

  [Test]
  public async Task AnUnknownEnvironment_FailsCheckWithFT3012_ListingTheCases()
  {
    var exit = await FlowthruCli.RunStandaloneAsync(["check", "--env", "Prod"], Configure);

    Assert.That(exit, Is.EqualTo(CheckExitCodes.CouldNotCheck));
    Assert.That(
      _err.ToString(),
      Does.Contain("FT3012").And.Contain("'Prod'").And.Contain("Development, Staging")
    );
  }

  [TestCase("list")]
  [TestCase("checks")]
  public async Task AnUnknownEnvironment_FailsCatalogCommandsWithFT3012_ListingTheCases(
    string command
  )
  {
    var exit = await FlowthruCli.RunStandaloneAsync(
      ["catalog", command, "--env", "Prod"],
      Configure
    );

    Assert.That(exit, Is.EqualTo(1));
    Assert.That(
      _err.ToString(),
      Does.Contain("FT3012").And.Contain("'Prod'").And.Contain("Development, Staging")
    );
  }

  [Test]
  public async Task AnEnvNoCatalogSelects_IsAUsageError_AndRunsNothing()
  {
    var exit = await FlowthruCli.RunStandaloneAsync(
      ["--env", "Staging"],
      services =>
        services.AddFlowthru(b =>
        {
          // The one-argument overload: the host ignores the environment.
          b.RegisterCatalog<StageCatalog>(_ => new StageCatalog());
          b.RegisterFlow<StageCatalog>(
            "main",
            c =>
              FlowBuilder.CreateFlow(
                "main",
                p =>
                  p.AddStep<int, int>(
                    "step",
                    x =>
                    {
                      _ran = true;
                      return x;
                    },
                    c.Seed,
                    c.Result
                  )
              )
          );
        })
    );

    Assert.That(exit, Is.EqualTo(2));
    Assert.That(_ran, Is.False);
    Assert.That(
      _err.ToString(),
      Does.Contain("--env Staging would change nothing").And.Contain("SelectEnvironment")
    );
  }

  [Test]
  public async Task AnUnknownFlow_IsAUsageError_NamingTheRegisteredFlows()
  {
    var exit = await FlowthruCli.RunStandaloneAsync(["--flow", "nope"], Configure);

    Assert.That(exit, Is.EqualTo(2));
    Assert.That(_ran, Is.False);
    Assert.That(_err.ToString(), Does.Contain("--flow nope").And.Contain("Registered flows:"));
  }
}
