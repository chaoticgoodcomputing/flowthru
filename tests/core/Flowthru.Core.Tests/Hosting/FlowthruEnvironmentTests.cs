using Flowthru.Hosting;

namespace Flowthru.Core.Tests.Hosting;

/// <summary>
/// ADR 0011: the environment resolves from <c>--env</c>, then
/// <c>DOTNET_ENVIRONMENT</c>, then <c>ASPNETCORE_ENVIRONMENT</c>, then
/// <c>Development</c>.
/// </summary>
[TestFixture]
[Category("Hosting")]
public class FlowthruEnvironmentTests
{
  private static Func<string, string?> Variables(params (string Name, string Value)[] set) =>
    name => set.FirstOrDefault(v => v.Name == name).Value;

  [Test]
  public void EnvFlag_WinsOverEveryVariable()
  {
    var environment = FlowthruEnvironment.Resolve(
      ["--flow", "Main", "--env", "Staging"],
      Variables(("DOTNET_ENVIRONMENT", "Production"), ("ASPNETCORE_ENVIRONMENT", "Production"))
    );

    Assert.That(environment, Is.EqualTo("Staging"));
  }

  [Test]
  public void EnvFlag_AcceptsTheEqualsForm()
  {
    var environment = FlowthruEnvironment.Resolve(["--env=Production"], Variables());

    Assert.That(environment, Is.EqualTo("Production"));
  }

  [Test]
  public void DotnetEnvironment_WinsOverAspNetCoreEnvironment()
  {
    var environment = FlowthruEnvironment.Resolve(
      [],
      Variables(("DOTNET_ENVIRONMENT", "Staging"), ("ASPNETCORE_ENVIRONMENT", "Production"))
    );

    Assert.That(environment, Is.EqualTo("Staging"));
  }

  [Test]
  public void AspNetCoreEnvironment_IsUsedWhenDotnetEnvironmentIsUnset()
  {
    var environment = FlowthruEnvironment.Resolve(
      [],
      Variables(("ASPNETCORE_ENVIRONMENT", "Production"))
    );

    Assert.That(environment, Is.EqualTo("Production"));
  }

  [Test]
  public void BlankVariables_AreSkipped()
  {
    var environment = FlowthruEnvironment.Resolve(
      [],
      Variables(("DOTNET_ENVIRONMENT", " "), ("ASPNETCORE_ENVIRONMENT", "Staging"))
    );

    Assert.That(environment, Is.EqualTo("Staging"));
  }

  [Test]
  public void NothingSet_DefaultsToDevelopment()
  {
    Assert.That(FlowthruEnvironment.Resolve([], Variables()), Is.EqualTo("Development"));
  }

  [Test]
  public void EnvFlagWithoutValue_Throws()
  {
    Assert.Throws<ArgumentException>(() => FlowthruEnvironment.Resolve(["--env"], Variables()));
  }

  [Test]
  public void AParsedArgument_WinsOverTheVariables_AndNoneFallsBackToThem()
  {
    var variables = Variables(("DOTNET_ENVIRONMENT", "Production"));

    Assert.Multiple(() =>
    {
      Assert.That(
        FlowthruEnvironment.FromArgumentOrVariables("Staging", variables),
        Is.EqualTo("Staging")
      );
      Assert.That(
        FlowthruEnvironment.FromArgumentOrVariables(null, variables),
        Is.EqualTo("Production")
      );
      Assert.That(
        FlowthruEnvironment.FromArgumentOrVariables(null, Variables()),
        Is.EqualTo("Development")
      );
    });
  }
}
