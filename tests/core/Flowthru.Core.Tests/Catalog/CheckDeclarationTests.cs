using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// ADR 0012: items declare row checks (<c>.CheckEach</c>) and value checks
/// (<c>.Check</c>) in their builder chain, with "should" labels, ids derived
/// from the labels, and a severity.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class CheckDeclarationTests
{
  public sealed record Company(string Id, decimal Rating);

  public sealed record Metrics(decimal R2Score, decimal MeanError);

  [Test]
  public void CheckEach_DerivesAKebabCaseIdFromTheLabel()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckEach(condition: c => c.Rating >= 0m, label: "Rating should NOT be negative!");

    var check = anchor.Checks.Single();
    Assert.That(check.Label, Is.EqualTo("Rating should NOT be negative!"));
    Assert.That(check.Id, Is.EqualTo("rating-should-not-be-negative"));
  }

  [Test]
  public void Check_IdCanBePinned()
  {
    var anchor = Item.Of<Metrics>("Metrics")
      .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1", id: "r2-max");

    Assert.That(anchor.Checks.Single().Id, Is.EqualTo("r2-max"));
  }

  [Test]
  public void Check_AllowsAnInterpolatedLabel()
  {
    const decimal max = 1m;
    var anchor = Item.Of<Metrics>("Metrics")
      .Check(condition: m => m.R2Score <= max, label: $"r2 score should be at most {max}");

    Assert.That(anchor.Checks.Single().Id, Is.EqualTo("r2-score-should-be-at-most-1"));
  }

  [Test]
  public void Severity_DefaultsToError()
  {
    var anchor = Item.Of<Metrics>("Metrics")
      .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1")
      .Check(
        condition: m => m.MeanError < 10m,
        label: "mean error should be small",
        severity: CheckSeverity.Warn
      );

    Assert.That(
      anchor.Checks.Select(c => c.Severity),
      Is.EqualTo(new[] { CheckSeverity.Error, CheckSeverity.Warn })
    );
  }

  [Test]
  public void Check_CapturesTheConditionSource()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative");

    Assert.That(anchor.Checks.Single().ConditionSource, Is.EqualTo("c => c.Rating >= 0m"));
  }

  [Test]
  public void Checks_SurviveALaterBind()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
      .Bind(b => b.Memory());

    Assert.That(
      anchor.Checks.Select(c => c.Id),
      Is.EqualTo(new[] { "rating-should-not-be-negative" })
    );
    Assert.That(anchor.Binding, Is.Not.Null);
  }

  public sealed class StageCatalog : CatalogAbstract<Stage>
  {
    public ItemAnchor<IEnumerable<Company>, Stage> CheckedThenBound =>
      Item.Of<IEnumerable<Company>>("Companies")
        .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
        .Check(
          condition: r => r.RowCount().MustBeGreaterThan(0),
          label: "companies should not be empty"
        )
        .Bind(
          (env, b) =>
            env switch
            {
              Stage.Development => b.Memory(),
              Stage.Staging => b.Memory(),
            }
        );

    public ItemAnchor<IEnumerable<Company>, Stage> BoundThenChecked =>
      Item.Of<IEnumerable<Company>>("Companies")
        .Bind(
          (env, b) =>
            env switch
            {
              Stage.Development => b.Memory(),
              Stage.Staging => b.Memory(),
            }
        )
        .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative");
  }

  [Test]
  public void Checks_SurviveALaterPerEnvironmentBind()
  {
    var anchor = new StageCatalog().CheckedThenBound;

    Assert.That(
      anchor.Checks.Select(c => c.Id),
      Is.EqualTo(new[] { "rating-should-not-be-negative", "companies-should-not-be-empty" })
    );
    Assert.That(anchor.BindsPerEnvironment, Is.True);
  }

  [Test]
  public void APerEnvironmentBinding_SurvivesALaterCheck()
  {
    var anchor = new StageCatalog().BoundThenChecked;

    Assert.That(anchor.BindsPerEnvironment, Is.True);
    Assert.That(anchor.Checks, Has.Count.EqualTo(1));
  }

  [Test]
  public void Checks_AreImmutableAcrossTheChain()
  {
    var bare = Item.Of<Metrics>("Metrics");
    var checkedAnchor = bare.Check(
      condition: m => m.R2Score <= 1m,
      label: "r2 score should be at most 1"
    );

    Assert.That(bare.Checks, Is.Empty);
    Assert.That(checkedAnchor.Checks, Has.Count.EqualTo(1));
  }

  [TestCase(BuiltinChecks.ShouldExist, null)]
  [TestCase(BuiltinChecks.ShouldConformToSchema, null)]
  [TestCase("rows should load", "every-row-should-deserialize")]
  [TestCase(BuiltinChecks.WriteTargetShouldBeReachable, "target-ok")]
  public void ADeclaredCheckReusingABuiltinCheck_IsRejected(string label, string? id)
  {
    var error = Assert.Throws<ArgumentException>(
      () => Item.Of<Metrics>("Metrics").Check(condition: m => true, label: label, id: id)
    );
    Assert.That(error!.Message, Does.Contain("built-in"));
  }

  [Test]
  public void TwoChecksWithTheSameId_AreRejected()
  {
    var anchor = Item.Of<Metrics>("Metrics")
      .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1");

    var error = Assert.Throws<ArgumentException>(
      () => anchor.Check(condition: m => m.R2Score < 2m, label: "R2 score should be at most 1")
    );
    Assert.That(error!.Message, Does.Contain("r2-score-should-be-at-most-1"));
  }

  [Test]
  public void TwoChecksWithTheSameLabel_AreRejected_EvenWithDifferentPinnedIds()
  {
    // A report addresses checks by label too (report[label: …]); the second
    // could never be reached.
    var anchor = Item.Of<Metrics>("Metrics")
      .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be sane", id: "r2-a");

    var error = Assert.Throws<ArgumentException>(
      () =>
        anchor.Check(condition: m => m.R2Score >= 0m, label: "r2 score should be sane", id: "r2-b")
    );
    Assert.That(error!.Message, Does.Contain("r2 score should be sane"));
  }

  [Test]
  public void TwoObservationsWithTheSameLabel_AreRejected()
  {
    var anchor = Item.Of<Metrics>("Metrics").Observe(metric: m => m.R2Score, label: "r2 score");

    Assert.Throws<ArgumentException>(
      () => anchor.Observe(metric: m => m.R2Score * 2, label: "r2 score")
    );
  }

  [TestCase("")]
  [TestCase("  ")]
  [TestCase("!!!")]
  public void ALabelWithNoIdCharacters_IsRejected(string label)
  {
    Assert.Throws<ArgumentException>(
      () => Item.Of<Metrics>("Metrics").Check(condition: m => true, label: label)
    );
  }

  [Test]
  public void CheckMethods_TakeNoEnvironmentArgument()
  {
    // Checks never vary by environment (ADR 0012): nothing on the check
    // surface accepts the environment type.
    var checkMethods = typeof(ItemAnchorBase<,,>)
      .GetMethods()
      .Concat(typeof(ItemAnchorCheckExtensions).GetMethods())
      .Where(m => m.Name.StartsWith("Check", StringComparison.Ordinal))
      .ToList();

    Assert.That(checkMethods, Is.Not.Empty);
    foreach (var method in checkMethods)
    {
      var envParameter = method.DeclaringType!.IsGenericTypeDefinition
        ? method.DeclaringType.GetGenericArguments()[1]
        : method.GetGenericArguments().Single(a => a.Name == "TEnv");
      foreach (var parameter in method.GetParameters().Skip(method.IsStatic ? 1 : 0))
      {
        Assert.That(
          Mentions(parameter.ParameterType, envParameter),
          Is.False,
          $"{method.Name}({parameter.Name}) mentions the environment type."
        );
      }
    }
  }

  private static bool Mentions(Type type, Type env) =>
    type == env || (type.IsGenericType && type.GetGenericArguments().Any(a => Mentions(a, env)));
}
