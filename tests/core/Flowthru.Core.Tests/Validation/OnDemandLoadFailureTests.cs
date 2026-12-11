using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Flow;
using Flowthru.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// <c>flowthru check</c> (ADR 0014) on an item whose stored data can't be
/// loaded: its on-demand checks are skipped and the item's report says it
/// didn't load, a failure of the item rather than a built-in check it never
/// declared.
/// </summary>
[TestFixture]
[Category("Validation")]
public class OnDemandLoadFailureTests
{
  public sealed record Company(string Id) : IStructuredSerializable;

  public sealed class MissingCatalog(string path) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Raw =>
      Declare(
        Item.Of<IEnumerable<Company>>("Raw")
          .CheckEach(
            condition: c => c.Id.Length > 0,
            label: "id should not be blank",
            at: CheckAt.OnDemand
          )
          .Bind(b => b.Json().AtPath(path))
      );

    public IItem<IEnumerable<Company>> Observed =>
      Declare(
        Item.Of<IEnumerable<Company>>("Observed")
          .Observe(metric: rows => rows.Count(), label: "row count", at: CheckAt.OnDemand)
          .Bind(b => b.Json().AtPath(path))
      );

    public IItem<IEnumerable<Company>> Copy => Declare(Item.Of<IEnumerable<Company>>("Copy"));

    public IItem<IEnumerable<Company>> ObservedCopy =>
      Declare(Item.Of<IEnumerable<Company>>("ObservedCopy"));
  }

  [Test]
  public async Task AnUnloadableItem_ReportsALoadFailure_NotAnUndeclaredShouldExist()
  {
    var missing = Path.Combine(Path.GetTempPath(), $"flowthru-missing-{Guid.NewGuid():N}.json");
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new MissingCatalog(missing));
      b.RegisterFlow<MissingCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<IEnumerable<Company>, IEnumerable<Company>>("copy", r => r, c.Raw, c.Copy)
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var report = await sp.GetRequiredService<IFlowthruService>().CheckAsync();

    var raw = report.Items.Single(i => i.ItemLabel == "Raw");
    Assert.That(
      raw.Results.Select(r => (r.Label, r.Outcome)),
      Is.EqualTo(new[] { ("id should not be blank", CheckOutcome.Skipped) })
    );
    Assert.That(raw.Loaded, Is.False);
    Assert.That(raw.LoadError!.Message, Is.Not.Empty);
    Assert.That(report.HasErrors, Is.True);
  }

  [Test]
  public async Task AnUnloadableItem_WithOnlyAnObservation_IsStillAFailure()
  {
    var missing = Path.Combine(Path.GetTempPath(), $"flowthru-missing-{Guid.NewGuid():N}.json");
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new MissingCatalog(missing));
      b.RegisterFlow<MissingCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<IEnumerable<Company>, IEnumerable<Company>>(
                "copy",
                r => r,
                c.Observed,
                c.ObservedCopy
              )
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var report = await sp.GetRequiredService<IFlowthruService>().CheckAsync();

    var observed = report.Items.Single(i => i.ItemLabel == "Observed");
    Assert.That(observed.Loaded, Is.False);
    Assert.That(report.HasErrors, Is.True);
  }
}
