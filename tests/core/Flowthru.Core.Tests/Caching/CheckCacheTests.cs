using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Caching;

/// <summary>
/// A cached check outcome stands in for running the check only for
/// the exact (definition hash, item fingerprint) pair it was recorded against,
/// within the check's <c>ttl:</c>, and only when it passed.
/// </summary>
[TestFixture]
[Category("Caching")]
public class CheckCacheTests
{
  public sealed record Company(string Id, decimal Rating);

  private static readonly DateTimeOffset T0 = new(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);

  private sealed class Clock(DateTimeOffset now) : TimeProvider
  {
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
  }

  // ── The definition hash ────────────────────────────────────────────────

  private static ItemCheck<IEnumerable<Company>> CheckOf(
    Func<
      ItemAnchor<IEnumerable<Company>, SingleEnvironment>,
      ItemAnchor<IEnumerable<Company>, SingleEnvironment>
    > declare
  ) => declare(Item.Of<IEnumerable<Company>>("Companies")).Checks.Single();

  [Test]
  public void TheDefinitionHash_IsTheLabelPlusTheConditionText()
  {
    var check = CheckOf(a =>
      a.CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
    );
    var same = CheckOf(a =>
      a.CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
    );
    var otherCondition = CheckOf(a =>
      a.CheckEach(condition: c => c.Rating > -1m, label: "rating should not be negative")
    );
    var otherLabel = CheckOf(a =>
      a.CheckEach(condition: c => c.Rating >= 0m, label: "rating should be positive")
    );

    Assert.That(check.ConditionSource, Is.EqualTo("c => c.Rating >= 0m"));
    Assert.That(same.DefinitionHash, Is.EqualTo(check.DefinitionHash));
    Assert.That(otherCondition.DefinitionHash, Is.Not.EqualTo(check.DefinitionHash));
    Assert.That(otherLabel.DefinitionHash, Is.Not.EqualTo(check.DefinitionHash));
  }

  [Test]
  public void EveryCheckKind_TakesATtl()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckEach(
        condition: c => c.Rating >= 0m,
        label: "rating should not be negative",
        ttl: TimeSpan.FromHours(6)
      )
      .Check(
        condition: r => r.RowCount().MustBeGreaterThan(0),
        label: "should not be empty",
        ttl: TimeSpan.FromHours(1)
      );
    var value = Item.Of<decimal>("R2")
      .Check(condition: r => r <= 1m, label: "r2 should be at most 1");

    Assert.That(
      anchor.Checks.Select(c => c.Ttl),
      Is.EqualTo(new TimeSpan?[] { TimeSpan.FromHours(6), TimeSpan.FromHours(1) })
    );
    Assert.That(value.Checks.Single().Ttl, Is.Null);
  }

  [Test]
  public void ANonPositiveTtl_IsRejected()
  {
    Assert.Throws<ArgumentOutOfRangeException>(
      () =>
        Item.Of<decimal>("R2")
          .Check(condition: r => r <= 1m, label: "r2 should be at most 1", ttl: TimeSpan.Zero)
    );
  }

  // ── Re-run rules ───────────────────────────────────────────────────────

  private static CheckCache CacheWith(
    Clock clock,
    CheckOutcome outcome,
    string hash = "hash",
    string fingerprint = "fp-1"
  )
  {
    var cache = new CheckCache(CacheManifest.Empty, clock);
    cache.Record("Companies", "ids-should-be-unique", hash, fingerprint, outcome);
    return cache;
  }

  [Test]
  public void APass_IsReused_ForTheSameHashAndFingerprint()
  {
    var clock = new Clock(T0);
    var cache = CacheWith(clock, CheckOutcome.Passed);
    clock.Now = T0.AddDays(30);

    Assert.That(
      cache.CanReuse("Companies", "ids-should-be-unique", "hash", "fp-1", ttl: null),
      Is.True
    );
  }

  [Test]
  public void AChangedDefinitionHash_ReRuns()
  {
    var cache = CacheWith(new Clock(T0), CheckOutcome.Passed);

    Assert.That(
      cache.CanReuse("Companies", "ids-should-be-unique", "edited", "fp-1", null),
      Is.False
    );
  }

  [Test]
  public void AChangedFingerprint_ReRuns()
  {
    var cache = CacheWith(new Clock(T0), CheckOutcome.Passed);

    Assert.That(
      cache.CanReuse("Companies", "ids-should-be-unique", "hash", "fp-2", null),
      Is.False
    );
  }

  [Test]
  public void AnExpiredTtl_ReRuns_AndAnUnexpiredOneReuses()
  {
    var clock = new Clock(T0);
    var cache = CacheWith(clock, CheckOutcome.Passed);
    var ttl = TimeSpan.FromHours(6);

    clock.Now = T0.AddHours(5);
    Assert.That(cache.CanReuse("Companies", "ids-should-be-unique", "hash", "fp-1", ttl), Is.True);
    clock.Now = T0.AddHours(6);
    Assert.That(cache.CanReuse("Companies", "ids-should-be-unique", "hash", "fp-1", ttl), Is.False);
  }

  [Test]
  public void AFailure_AlwaysReRuns()
  {
    var cache = CacheWith(new Clock(T0), CheckOutcome.Failed);

    Assert.That(
      cache.CanReuse("Companies", "ids-should-be-unique", "hash", "fp-1", null),
      Is.False
    );
  }

  [Test]
  public void AnItemWithoutAFingerprint_AlwaysReRuns()
  {
    var cache = new CheckCache(CacheManifest.Empty, new Clock(T0));
    cache.Record(
      "Companies",
      "ids-should-be-unique",
      "hash",
      itemFingerprint: null,
      CheckOutcome.Passed
    );

    Assert.That(cache.CanReuse("Companies", "ids-should-be-unique", "hash", null, null), Is.False);
  }

  [Test]
  public void ANewCheck_OnACachedItem_IsAMiss_WhileItsSiblingIsReused()
  {
    var cache = CacheWith(new Clock(T0), CheckOutcome.Passed);

    Assert.That(cache.CanReuse("Companies", "ids-should-be-unique", "hash", "fp-1", null), Is.True);
    Assert.That(cache.CanReuse("Companies", "should-not-be-empty", "hash", "fp-1", null), Is.False);
  }

  [Test]
  public void Force_ReRunsEverything()
  {
    var manifest = CacheWith(new Clock(T0), CheckOutcome.Passed).ApplyTo(CacheManifest.Empty);
    var forced = new CheckCache(manifest, new Clock(T0), force: true);

    Assert.That(
      forced.CanReuse("Companies", "ids-should-be-unique", "hash", "fp-1", null),
      Is.False
    );
  }

  [Test]
  public void AResourceCheck_AlwaysRuns_UnlessGivenATtl()
  {
    var clock = new Clock(T0);
    var cache = new CheckCache(CacheManifest.Empty, clock);
    cache.RecordResource(
      "AppDbContext",
      "database-should-be-reachable",
      "hash",
      CheckOutcome.Passed
    );
    clock.Now = T0.AddMinutes(1);

    Assert.That(
      cache.CanReuseResource("AppDbContext", "database-should-be-reachable", "hash", ttl: null),
      Is.False
    );
    Assert.That(
      cache.CanReuseResource(
        "AppDbContext",
        "database-should-be-reachable",
        "hash",
        TimeSpan.FromMinutes(5)
      ),
      Is.True
    );
    clock.Now = T0.AddMinutes(5);
    Assert.That(
      cache.CanReuseResource(
        "AppDbContext",
        "database-should-be-reachable",
        "hash",
        TimeSpan.FromMinutes(5)
      ),
      Is.False
    );
  }

  [Test]
  public void AResourceCheck_TakesATtl()
  {
    var checks = Resource
      .Of(ServiceDependency.Of<string>())
      .Using<string>()
      .Check(
        condition: (s, _) => Task.FromResult(s.Length > 0),
        label: "connection string should be set",
        ttl: TimeSpan.FromMinutes(5)
      );

    Assert.That(checks.Single().Ttl, Is.EqualTo(TimeSpan.FromMinutes(5)));
    Assert.That(checks.Single().DefinitionHash, Is.Not.Empty);
  }

  // ── Persisting ─────────────────────────────────────────────────────────

  [Test]
  public void RecordedOutcomes_SurviveARoundTripThroughTheManifest()
  {
    var clock = new Clock(T0);
    var cache = CacheWith(clock, CheckOutcome.Passed);
    cache.RecordResource(
      "AppDbContext",
      "database-should-be-reachable",
      "rhash",
      CheckOutcome.Passed
    );

    var reloaded = new CheckCache(cache.ApplyTo(CacheManifest.Empty), clock);

    Assert.That(
      reloaded.CanReuse("Companies", "ids-should-be-unique", "hash", "fp-1", null),
      Is.True
    );
    Assert.That(
      reloaded.CanReuseResource(
        "AppDbContext",
        "database-should-be-reachable",
        "rhash",
        TimeSpan.FromHours(1)
      ),
      Is.True
    );
  }

  [Test]
  public void AnInvalidMark_StandsUntilCleared_AndIsReportedAsAChange()
  {
    var clock = new Clock(T0);
    var cache = new CheckCache(CacheManifest.Empty, clock);
    cache.MarkInvalid(
      "Companies",
      TestMarks.Failed("ids-should-be-unique", "ids should be unique", "2 duplicates")
    );

    var change = cache.InvalidityChanges()["Companies"];
    Assert.That(change.Mark?.Earliest().Key, Is.EqualTo("ids-should-be-unique"));
    var reloaded = new CheckCache(
      CacheManifest.Empty,
      new Dictionary<string, InvalidItemMark> { ["Companies"] = change.Mark! },
      clock
    );
    Assert.That(
      reloaded.InvalidMark("Companies")?.Earliest().Key,
      Is.EqualTo("ids-should-be-unique")
    );
    Assert.That(
      cache.ApplyTo(CacheManifest.Empty).Items,
      Is.Empty,
      "marks aren't cache: the manifest never holds them"
    );

    clock.Now = T0.AddMinutes(1);
    reloaded.ClearInvalid("Companies");
    Assert.That(reloaded.InvalidMark("Companies"), Is.Null);
    Assert.That(
      reloaded.InvalidityChanges()["Companies"],
      Is.EqualTo(new Flowthru.State.InvalidityChange(null, T0.AddMinutes(1)))
    );
  }

  // ── Observed values ─────────────────────────────────────────

  [Test]
  public void AnObservedValue_IsReused_OnlyForItsFingerprintAndDefinition()
  {
    var cache = new CheckCache(CacheManifest.Empty, new Clock(T0));
    cache.RecordObservation("Companies", "mean-rating", "hash", "fp-1", "0.76", T0);
    var reloaded = new CheckCache(cache.ApplyTo(CacheManifest.Empty), new Clock(T0));

    var entry = reloaded.ReusableObservation("Companies", "mean-rating", "hash", "fp-1");
    Assert.That(entry, Is.EqualTo(new ObservationCacheEntry("hash", "fp-1", "0.76", T0)));
    Assert.That(reloaded.ReusableObservation("Companies", "mean-rating", "hash", "fp-2"), Is.Null);
    Assert.That(reloaded.ReusableObservation("Companies", "mean-rating", "other", "fp-1"), Is.Null);
    Assert.That(reloaded.ReusableObservation("Companies", "mean-rating", "hash", null), Is.Null);
  }

  [Test]
  public void ObservedValues_MergeLastWriteWins_NextToCheckResults()
  {
    var older = new CheckCache(CacheManifest.Empty, new Clock(T0));
    older.RecordObservation("Companies", "mean-rating", "hash", "fp-1", "0.5", T0);
    var newer = new CheckCache(CacheManifest.Empty, new Clock(T0));
    newer.RecordObservation("Companies", "mean-rating", "hash", "fp-2", "0.76", T0.AddMinutes(1));
    newer.Record("Companies", "ids-should-be-unique", "hash", "fp-2", CheckOutcome.Passed);

    var merged = older.ApplyTo(newer.ApplyTo(CacheManifest.Empty));

    var entry = merged.Items["Companies"];
    Assert.That(entry.Observations["mean-rating"].Value, Is.EqualTo("0.76"));
    Assert.That(entry.Checks.ContainsKey("ids-should-be-unique"), Is.True);
  }
}
