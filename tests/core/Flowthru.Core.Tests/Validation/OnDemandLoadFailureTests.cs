using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Flow;
using Flowthru.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// <c>flowthru check</c> (ADR 0014) on an item whose stored data can't be
/// loaded: its on-demand checks are skipped and the load failure is reported
/// as itself, not as a built-in check the item never declared.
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

    public IItem<IEnumerable<Company>> Copy => Declare(Item.Of<IEnumerable<Company>>("Copy"));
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
    Assert.That(report.LoadFailures.Select(f => f.ItemLabel), Is.EqualTo(new[] { "Raw" }));
    Assert.That(report.LoadFailures[0].Detail, Is.Not.Empty);
    Assert.That(report.HasErrors, Is.True);
  }
}
