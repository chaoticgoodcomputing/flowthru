// SKETCH — open question 36 (observations: computed values, not pass/fail).
// Illustration only; never compiled. See /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.
#if FLOWTHRU_PROTOTYPE_ILLUSTRATION

// ─────────────────────────────────────────────────────────────────────────────
// The idea
// ─────────────────────────────────────────────────────────────────────────────
//
// DECIDED: an observation's metric is plain LINQ over the rows. It computes a
// value, records it, reports it, and never passes or fails.
//
// That deliberately differs from dataset checks, whose conditions use the
// ODCS-named fold builder (`r => r.DuplicateValues(…).MustBe(0)`). Checks gate
// runs, so they must be streamable, exportable to ODCS, and pushable to a
// store. Observations gate nothing, so they get full LINQ instead, and give up
// those three properties:
//   - Not streamable: the engine hands each metric the loaded snapshot (the
//     same one checks and steps share), or a separate read. During a streamed
//     transfer, observations run on that separate read afterwards.
//   - Not exported to ODCS (there's no ODCS concept for them anyway).
//   - Never pushed down to a store.

public partial class Catalog
{
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(Item.Of<IEnumerable<CompanySchema>>("Companies")
      .Constrain(t => t with { CanWrite = false })
      // … checks as in Data/_01_Raw/Catalog.Raw.cs …

      .Observe(metric: rows => rows.Count(), label: "row count")
      .Observe(metric: rows => rows.Count(c => c.CompanyRating.Length == 0), label: "blank ratings")
      .Observe(
        metric: rows => rows
          .CountBy(c => c.CompanyLocation)
          .OrderByDescending(kv => kv.Value)
          .Take(10),
        label: "rows per location (top 10)")

      .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv")));

  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
      // … checks …
      .Observe(metric: rows => rows.Average(c => c.CompanyRating), label: "mean rating")
      .Observe(
        metric: rows => rows
          .GroupBy(c => c.IataApproved)
          .ToDictionary(g => g.Key, g => g.Average(c => c.CompanyRating)),
        label: "mean rating by iata approval")

      .Bind(b => b.Parquet().AtPath("_02_Intermediate/Datasets/preprocessed_companies.parquet")));

  // Singleton items observe the value itself:
  //   .Observe(metric: m => m.R2Score, label: "r2 score")
}

// ─────────────────────────────────────────────────────────────────────────────
// How observations differ from Info checks
// ─────────────────────────────────────────────────────────────────────────────
//
//   Info check    an assertion whose *outcome* is recorded but never surfaced
//                 ("rating should be between 0 and 1: 3 offending rows").
//   Observation   a *value* recorded every time ("mean rating: 0.76").
//
// Both are non-gating; they answer different questions.

// ─────────────────────────────────────────────────────────────────────────────
// Engine behavior
// ─────────────────────────────────────────────────────────────────────────────
//
// - Timing: the same `at:` and CheckAt. Auto resolves to the timings where
//   the value describes stored data: AfterWrite for produced items (BeforeWrite
//   only for Memory bindings), BeforeRead for inputs, plus OnDemand.
// - Evaluation: over the loaded snapshot, after the checks' single pass. Each
//   metric may enumerate the rows as often as its LINQ needs.
// - Caching: cached by item fingerprint like checks. An unchanged item
//   reports its cached value rather than recomputing it.
// - Output: a run-report section, JSON metadata, and `flowthru check`
//   (OnDemand prints every observation for the selected environment;
//   values below are illustrative):
//
//     Companies
//       row count                 10,000
//       blank ratings             4,986
//       rows per location (top)   Mars 412, Moon 398, …
//
// - History: each recorded value is stored with its RecordedAt. That enables a
//   later step, not part of this sketch: checks against previous runs, e.g.
//   `r.RowCount().MustBeWithin(percent: 20, of: Previous.Value)`.

// ─────────────────────────────────────────────────────────────────────────────
// FUnit
// ─────────────────────────────────────────────────────────────────────────────

[FUnitItemTests(nameof(Catalog.PreprocessedCompanies))]
public class PreprocessedCompaniesObservationTests : FUnitCatalogContext
{
  // Observations are values, so they're asserted in the body, by label. (A
  // `[Observes(label:, value:)]` attribute can't carry a decimal: attribute
  // arguments must be constants of a limited set of types.)
  [JsonFixture("Fixtures/preprocessed_companies_typical.json")]
  public void Typical_MeanRating(ItemReport<PreprocessedCompanySchema> report) =>
    Assert.That(report.Observed<decimal>(label: "mean rating"), Is.EqualTo(0.76m));
}

#endif
