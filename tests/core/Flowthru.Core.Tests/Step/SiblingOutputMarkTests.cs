using Flowthru.State;
using Flowthru.Caching;
using Flowthru.Core.Tests.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Prelude;
using Flowthru.Step;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.Runtime;
using Company = Flowthru.Core.Tests.Caching.CheckCacheFlowTests.Company;

namespace Flowthru.Core.Tests.Step;

/// <summary>
/// A rewrite replaces the mark: when one of a step's outputs fails its
/// <c>AfterWrite</c> checks, a sibling whose new data stands in its store
/// and passed its own checks has its mark cleared, as a fully successful
/// step would; a sibling whose staged write was discarded keeps its old data
/// and its old mark.
/// </summary>
[TestFixture]
public class SiblingOutputMarkTests
{
  private static IItem<IEnumerable<Company>> Checked(
    string label,
    CheckCacheFlowTests.FingerprintedStore<IEnumerable<Company>> store
  ) =>
    TestItems.Bind(
      Item.Of<IEnumerable<Company>>(label)
        .CheckEach(
          condition: c => c.Rating >= 0m,
          label: "rating should not be negative",
          at: CheckAt.AfterWrite
        )
        .Bind(_ => store.Binding())
    );

  /// <summary>A step of a run holding <paramref name="marks"/>.</summary>
  private static Flowthru.Flow.StepRun Run(MarkLedger marks) =>
    new(
      Flowthru.Core.Tests.Flow.TestRuns.With(marks: marks),
      outputsStaged: false,
      redirectsToStaging: false
    );

  private static InvalidItemMark OldMark() =>
    TestMarks.Mark("old", "an old check should hold", "failed before", DateTimeOffset.UtcNow);

  [Test]
  public async Task ARewrittenSiblingThatPassed_HasItsMarkCleared_WhenAnotherOutputFails()
  {
    var a = Checked("A", new());
    var b = Checked("B", new());
    var marks = new MarkLedger(
      new Dictionary<string, InvalidItemMark> { ["A"] = OldMark(), ["B"] = OldMark() }
    );

    var saved = await StepOutputs
      .Save(
        Run(marks),
          StepOutputs.Of<IEnumerable<Company>>(a, [new Company("A1", 1m)]),
          StepOutputs.Of<IEnumerable<Company>>(b, [new Company("B1", -1m)])
        )
        .Run();

    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    var failure = (RuntimeError.CheckFailed)((EffResult<FlowUnit>.Failure)saved).Error;
    Assert.That(failure.ItemLabel, Is.EqualTo("B"));
    Assert.That(
      marks.InvalidMark("A"),
      Is.Null,
      "A was rewritten and passed: its mark is replaced"
    );
    Assert.That(marks.InvalidityChanges()["A"].Mark, Is.Null);
    Assert.That(
      marks.InvalidMark("B")!.Failures.Values.Select(f => f.CheckLabel),
      Is.EqualTo(new[] { "rating should not be negative" }),
      "B's mark is replaced by what it failed now"
    );
  }

  [Test]
  public async Task ASiblingThatFailedToo_KeepsItsNewMark()
  {
    var a = Checked("A", new());
    var b = Checked("B", new());
    var marks = new MarkLedger();

    await StepOutputs
      .Save(
          Run(marks),
          StepOutputs.Of<IEnumerable<Company>>(a, [new Company("A1", -1m)]),
          StepOutputs.Of<IEnumerable<Company>>(b, [new Company("B1", -1m)])
        )
        .Run();

    Assert.That(marks.InvalidMark("A"), Is.Not.Null);
    Assert.That(marks.InvalidMark("B"), Is.Not.Null);
  }

  [Test]
  public async Task ASiblingWhoseStagedWriteWasDiscarded_KeepsItsOldDataAndMark()
  {
    var path = Path.Combine(Path.GetTempPath(), $"sibling-{Guid.NewGuid():N}.json");
    try
    {
      var a = TestItems.Bind(
        Item.Of<IEnumerable<Company>>("A")
          .CheckEach(
            condition: c => c.Rating >= 0m,
            label: "rating should not be negative",
            at: CheckAt.AfterWrite
          )
          .Bind(b => b.Json().AtPath(path))
      );
      var b = Checked("B", new());
      var old = OldMark();
      var marks = new MarkLedger(new Dictionary<string, InvalidItemMark> { ["A"] = old });

      await StepOutputs
        .Save(
            Run(marks),
            StepOutputs.Of<IEnumerable<Company>>(a, [new Company("A1", 1m)]),
            StepOutputs.Of<IEnumerable<Company>>(b, [new Company("B1", -1m)])
          )
          .Run();

      Assert.That(File.Exists(path), Is.False, "A's staged write was discarded");
      Assert.That(marks.InvalidMark("A"), Is.EqualTo(old));
    }
    finally
    {
      File.Delete(path);
    }
  }
}
