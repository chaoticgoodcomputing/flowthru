using Flowthru.Caching;
using Flowthru.Core.Tests.Caching;
using Flowthru.State;
using Microsoft.Extensions.Time.Testing;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// The mark ledger: a run's invalid marks, loaded from the recorded metadata
/// and saved back as changes, with nothing in the cache manifest.
/// </summary>
[TestFixture]
[Category("State")]
public class MarkLedgerTests
{
  private static readonly DateTimeOffset T0 = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

  [Test]
  public void AnInvalidMark_StandsUntilCleared_AndIsReportedAsAChange()
  {
    var clock = new FakeTimeProvider(T0);
    var ledger = new MarkLedger(clock: clock);
    ledger.MarkInvalid(
      "Companies",
      TestMarks.Failed("ids-should-be-unique", "ids should be unique", "2 duplicates")
    );

    var change = ledger.InvalidityChanges()["Companies"];
    Assert.That(change.Mark?.Earliest().Key, Is.EqualTo("ids-should-be-unique"));
    Assert.That(change.At, Is.EqualTo(T0));

    var reloaded = new MarkLedger(
      new Dictionary<string, InvalidItemMark> { ["Companies"] = change.Mark! },
      clock
    );
    Assert.That(
      reloaded.InvalidMark("Companies")?.Earliest().Key,
      Is.EqualTo("ids-should-be-unique")
    );
    Assert.That(reloaded.InvalidityChanges(), Is.Empty, "loading a mark changes nothing");

    clock.Advance(TimeSpan.FromMinutes(1));
    reloaded.ClearInvalid("Companies");
    Assert.That(reloaded.InvalidMark("Companies"), Is.Null);
    Assert.That(
      reloaded.InvalidityChanges()["Companies"],
      Is.EqualTo(new InvalidityChange(null, T0.AddMinutes(1)))
    );
  }

  [Test]
  public void ClearingAnUnmarkedItem_ChangesNothing()
  {
    var ledger = new MarkLedger();

    ledger.ClearInvalid("Companies");

    Assert.That(ledger.InvalidityChanges(), Is.Empty);
  }

  [Test]
  public void AddingToAMark_KeepsTheChecksAlreadyInIt()
  {
    var ledger = new MarkLedger(
      new Dictionary<string, InvalidItemMark>
      {
        ["Companies"] = TestMarks.Mark("rating", "rating should not be negative", "1 row", T0),
      }
    );

    ledger.AddToMark("Companies", TestMarks.Failed("ids", "ids should be unique", "2 duplicates"));

    Assert.That(
      ledger.InvalidMark("Companies")!.Failures.Keys,
      Is.EquivalentTo(new[] { "rating", "ids" })
    );
  }

  [Test]
  public void AMarkWithNoFailedCheck_IsRefused()
  {
    var ledger = new MarkLedger();

    Assert.Throws<ArgumentException>(
      () => ledger.MarkInvalid("Companies", new Dictionary<string, MarkedFailure>())
    );
  }
}
