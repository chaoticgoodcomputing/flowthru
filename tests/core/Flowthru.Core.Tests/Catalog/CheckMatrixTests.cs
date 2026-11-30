using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Flow;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// ADR 0013: the resolved checks × timings matrix is shown, not written. It's
/// derived per environment from each item's role in the flows and its
/// binding's traits.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class CheckMatrixTests
{
  public sealed record Company(string Id, decimal Rating);

  public sealed class Catalog : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Raw =>
      Declare(
        Item.Of<IEnumerable<Company>>("Raw")
          .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
#pragma warning disable FT1402 // The matrix shows the sample cell as asked for but impossible.
          .Check(
            condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
            label: "ids should be unique",
            at: CheckAt.PreFlightSample | CheckAt.OnDemand
          )
#pragma warning restore FT1402
          .Bind(_ => new LossyBinding())
      );

    public IItem<IEnumerable<Company>> Cleaned =>
      Declare(
        Item.Of<IEnumerable<Company>>("Cleaned")
          .CheckEach(condition: c => c.Rating <= 1m, label: "rating should be at most 1")
          .Bind(_ => new LossyBinding())
      );

    public IItem<IEnumerable<Company>> Scratch =>
      Declare(
        Item.Of<IEnumerable<Company>>("Scratch")
          .CheckEach(
            condition: c => c.Id.Length > 0,
            label: "id should not be blank",
            at: CheckAt.AfterWrite
          )
      );
  }

  private static IReadOnlyList<CheckTimingRow> Matrix()
  {
    var c = new Catalog();
    var flow = FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Company>, IEnumerable<Company>>("clean", r => r, c.Raw, c.Cleaned)
          .AddStep<IEnumerable<Company>, IEnumerable<Company>>(
            "scratch",
            r => r,
            c.Cleaned,
            c.Scratch
          )
    );
    return CheckMatrix.Of(flow);
  }

  [Test]
  public void EveryDeclaredCheck_HasARowWithItsResolvedTimings()
  {
    var rows = Matrix();

    Assert.That(
      rows.Select(r => (r.ItemLabel, r.CheckLabel, r.Role, r.Resolved.At, r.Resolved.Unhonored)),
      Is.EqualTo(
        new (string, string, ItemRole, CheckAt, CheckAt)[]
        {
          (
            "Raw",
            "rating should not be negative",
            new ItemRole.Unwritten(),
            CheckAt.PreFlightSample | CheckAt.BeforeRead,
            CheckAt.Auto
          ),
          (
            "Raw",
            "ids should be unique",
            new ItemRole.Unwritten(),
            CheckAt.OnDemand,
            CheckAt.PreFlightSample
          ),
          (
            "Cleaned",
            "rating should be at most 1",
            new ItemRole.Written(),
            CheckAt.Promise,
            CheckAt.Auto
          ),
          (
            "Scratch",
            "id should not be blank",
            new ItemRole.Memory(),
            CheckAt.BeforeWrite,
            CheckAt.Auto
          ),
        }
      )
    );
  }

  [Test]
  public void TheRenderedMatrix_MarksSelectedPossibleImpossibleAndUnhonoredCells()
  {
    var text = CheckMatrix.Render(Matrix());

    var lines = text.Split('\n');
    Assert.That(lines[0], Does.Contain("PreFlightSample").And.Contain("OnDemand"));
    Assert.That(Cells(lines, "ids should be unique"), Is.EqualTo("!  ○  -  -  ○  ●"));
    Assert.That(Cells(lines, "rating should be at most 1"), Is.EqualTo("-  -  ●  ●  ○  ○"));
    Assert.That(Cells(lines, "id should not be blank"), Is.EqualTo("-  -  ●  -  -  -"));
  }

  private static string Cells(string[] lines, string check) =>
    lines.Single(l => l.Contains(check, StringComparison.Ordinal))[^16..].TrimEnd();

  private sealed record LossyBinding : IBinding<IEnumerable<Company>>
  {
    public string Format => "lossy";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public BindingTraits Traits => new() { LossyRoundTrip = true };

    public IBinding<IEnumerable<Company>> WithValues(IReadOnlyDictionary<string, string> values) =>
      this;

    public Flowthru.Data.Storage.IStorageAdapter<IEnumerable<Company>> CreateAdapter(
      BindingContext context
    ) => new Flowthru.Data.Storage.MemoryStorageAdapter<IEnumerable<Company>>();
  }
}
