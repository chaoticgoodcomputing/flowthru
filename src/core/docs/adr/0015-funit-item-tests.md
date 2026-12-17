---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.FUnit.SourceGenerators/ItemTestRunnerGenerator.cs
  - /src/core/Flowthru.FUnit.SourceGenerators/ItemTestAnalyzer.cs
  - /src/core/Flowthru.Core/Data/Catalog/FixtureAttribute.cs
  - /examples/starter/SpaceflightsFUnit/src/SpaceflightsFUnit/Catalogs/_01_Raw/Catalog.Raw.cs
---

# FUnit tests catalog items against fixtures in any format, declaring outcomes by check label

Checks ([0012](/src/core/docs/adr/0012-catalog-items-declare-checks.md)) are code, and a check with a wrong boundary (`< 1m` where `<= 1m` was meant) passes silently on real data until the day it doesn't. FUnit already tests steps next to their definitions ([FUnitStepTestAttribute.cs](/src/core/Flowthru.FUnit/FUnitStepTestAttribute.cs)); items need the same. Two things stood in the way. An item's format was welded to the item, so a test couldn't feed a CSV to an item stored in a database. And there was no way to name the check a test expects to fail. Binding descriptions ([0011](/src/core/docs/adr/0011-items-bound-in-place-per-environment.md)) remove the first obstacle: a test can replace an item's binding without ever running the production one.

## Decided

- **Item tests live in the catalog file, one nested class per item.** `[FUnitItemTests(nameof(Companies))] public class CompaniesTests : FUnitCatalogContext`, parallel to step tests.
- **Each test names its own fixture file, with a format attribute.** Every format extension ships its own attribute deriving from a common `FixtureAttribute`: `[CsvFixture("Fixtures/companies_duplicate_id.csv")]`, `[JsonFixture("…")]`, `[ExcelFixture("…", Sheet = "Sheet1")]`. Format options are ordinary named properties. The attribute *is* the binding injection: for that test, the item is bound to the fixture instead of its own `.Bind`. Paths resolve relative to the source file; Flowthru prescribes no fixture folder layout. An analyzer (FU202) checks the format can represent the item's schema (`[CsvFixture]` on a nested schema is a build error), by the rule each fixture attribute declares with `[FixtureHolds]`. JSON is the recommended default fixture format: it's hand-editable and, unlike CSV, keeps null distinct from "" and keeps numeric types.
- **Outcomes are declared Gherkin-style, by exact label.** `[Fails(label: "ids should be unique")]`: together, the `[Fails]` attributes are the *exact* set of failures, and every other check must pass or be skipped. A test with no `[Fails]` asserts that nothing fails. `[Passes(label: "…")]` asserts that a check ran and passed rather than being skipped, which pins boundaries. `[Skips(label: "…")]` asserts that a check was skipped because a prerequisite failed. Built-in checks the item declares are named through `const string` labels: `[Fails(label: BuiltinChecks.ShouldConformToSchema)]`.
- **A fixture that doesn't load fails its test.** Not loading is an environment error, not a check outcome, so the report carries it apart from the checks (`report.Loaded`, `report.LoadError`). A test that expects it says so with `[FailsToLoad]`, optionally matching part of the error; with it, a fixture that loads fails the test, and `[Fails]` or `[Passes]` on a declared check is a build error (FU207), since no check can run. A bad path fails only the tests that name that fixture, never the rest of the class. There is no build-time path check. *(2026-12-11: amended. Every item now runs "should exist" by default, and FUnit item tests run it like any other check the item runs. So for an item that keeps the default, a missing or malformed fixture fails "should exist" before the load, and the test declares `[Fails(label: BuiltinChecks.ShouldExist)]`. `[FailsToLoad]` remains only for an item that opted out with `.WithoutCheckExists()`.)*
- **No generated symbols.** Tests name checks by their label text, not by generated constants.
  - At test time, FUnit knows every check registered on the item, so a label that matches none fails the test with "did you mean …?".
  - At build time, an analyzer flags unknown labels (FU200) and reports items whose tests never fail a check (FU201). Where it can't attribute checks to an item (checks built in shared helper methods), it stays quiet for that item, and the test-time check is the backstop.
  - When a label is reworded, a code fix updates the tests that name it.
- **The method body is optional.** It receives an `ItemReport<TRow>` for assertions the attributes can't express, such as which rows offended: `report[label: "ids should be unique"].Offenders`. A purely declarative test keeps an empty `{ }` body. Stacked fixture attributes generate one test case per file, each held to the same outcome and body.
- **Test methods are checked at build time.** A method in an item-test class with neither a fixture nor `[FUnitItemTest]` never runs (FU203); fixtures (FU204) or outcome attributes (FU205) on an `[FUnitItemTest]` method are ignored; a fixture test's signature must be one FUnit can call (FU206).
- **In-memory data is bring-your-own.** The inline form `[FUnitItemTest]` with `Evaluate(…)` accepts any `IEnumerable<TRow>`, from hand-written rows, Bogus, AutoFixture or anything else. FUnit adds two thin helpers: `Samples.FromFixture(…).Append(…).Change(…)` (changes via `with`, since schemas are immutable) and `Samples.Generate(n, i => …)` for volume, which is how thresholds and volume checks get tested. Property-based item tests (generate many inputs, shrink a failure to a minimal row) are a later, optional adapter package backed by CsCheck. Inline rows have no storage, so their report holds only the declared checks, never built-ins.
- **Item tests evaluate every check at full depth, fresh.** Timings ([0013](/src/core/docs/adr/0013-check-timing.md)) and the check cache ([0014](/src/core/docs/adr/0014-check-results-cached-per-fingerprint.md)) don't apply; configuration overrides are ignored.

## Public API surface (Flow / Catalog developer)

```csharp
#if FUNIT_ENABLED
[FUnitItemTests(nameof(Companies))]
public class CompaniesTests : FUnitCatalogContext
{
  [CsvFixture("Fixtures/companies_typical.csv")]
  public void Typical_PassesEveryCheck() { }

  [CsvFixture("Fixtures/companies_duplicate_id.csv")]
  [Fails(label: "ids should be unique")]
  public void DuplicateId_FailsUniqueness(ItemReport<CompanySchema> report) =>
    Assert.That(
      report[label: "ids should be unique"].Offenders.Select(c => c.Id).Distinct(),
      Is.EqualTo(new[] { "3888" }));

  [CsvFixture("Fixtures/companies_missing_iata_column.csv")]
  [Fails(label: BuiltinChecks.ShouldConformToSchema)]
  [Skips(label: "ids should be unique")]
  public void MissingColumn_FailsSchemaConformance() { }

  [FUnitItemTest]
  public void BlankRating_IsAllowed()
  {
    var report = Evaluate(Samples.Of(new CompanySchema { Id = "C1", CompanyRating = "", IataApproved = "t" }));
    Assert.That(report.Passed(label: "rating should be a percentage or blank"));
  }
}
#endif
```

## Extension surface (Extension developer)

Each format extension ships a `FixtureAttribute` subclass with its options as named properties. The subclass declares which items its format can hold with `[FixtureHolds(FixtureShapes…, schemaInterfaces…)]`, which FU202 reads at build time, and enforces the same rule when it creates the fixture binding.

## Considered options

- **Generated `Checks.<Item>.<Name>` constants.** Rename-safe, but the generator would have to scan builder calls and attribute them to items, a new and fragile generator pattern for the repo. When it couldn't (a helper method), the symbol simply wouldn't exist and the user would have no workaround. Matching by label keeps the test run as a guaranteed backstop and makes analyzer failures soft.
- **Asserting user-defined exceptions.** Exceptions are control flow; checks are a report. The first throw would stop evaluation, so "this failed and nothing else did" couldn't be expressed, and Core models failures as values, not exceptions.
- **A single generic fixture attribute (`[Fixture<Csv>("…")]`).** Format options don't fit a generic attribute; per-format attributes make them ordinary named properties.
- **Prescribing a fixture folder layout.** Rejected: each test names its own file.

## Consequences

- **Flow / Catalog developer**: checks get unit tests next to them, readable as scenarios. Example projects keep fixtures beside the C#, in `src/<Name>/Catalogs/_NN_<Name>/Fixtures/`, so the rules that ignore run outputs in `data/` never reach them; the `dotnet new` templates follow.
- **Extension developer**: one attribute per format.
- **Core developer**: FUnit's generated runner injects fixture bindings and evaluates checks. `[FixtureHolds]` and `FixtureShapes` are public Core types, so format extensions can declare their rule. The item-test analyzers (FU200–FU207) join FUnit's analyzer package.
