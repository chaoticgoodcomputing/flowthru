# Flowthru.FUnit

An inline step-test framework for Flowthru pipelines. Tests live in the same file as the Step
they exercise — a nested `Tests : FUnitContext` class behind a `#if FUNIT_ENABLED` guard — so a
Step's transform and its assertions never drift apart. `FUnitContext` gives you typed Step
invocation, sample-data helpers, and a per-test DI container; a bundled source generator reads
each `[FUnitStepTest]` and emits the runner classes so `dotnet test` discovers the tests under
NUnit, xUnit, or MSTest with no framework attribute in your code.

[![coverage](https://codecov.io/gh/chaoticgoodcomputing/flowthru/branch/main/graph/badge.svg?component=flowthru_funit)](https://codecov.io/gh/chaoticgoodcomputing/flowthru)

## Install

```bash
dotnet add package Flowthru.FUnit
```

Nest a `Tests` class inside the Step, invoke its `Create()` transform, and assert on the result:

```csharp
[FlowthruStep]
public static class PreprocessCompaniesStep
{
    public static Func<IEnumerable<CompanySchema>, IEnumerable<PreprocessedCompanySchema>> Create(
        ILogger logger) => input => /* … */;

#if FUNIT_ENABLED
    public class Tests : FUnitContext
    {
        [FUnitStepTest(typeof(PreprocessCompaniesStep))]
        public void ValidRecord_ParsesCorrectly()
        {
            var input = Samples.Of(new CompanySchema { Id = "C1", CompanyRating = "90%" });

            var result = Invoke(Create(NullLogger.Instance), input).ToList();

            Assert.That(result, Has.Count.EqualTo(1));
            Assert.That(result[0].CompanyRating, Is.EqualTo(0.90m));
        }
    }
#endif
}
```

The `#if FUNIT_ENABLED` guard keeps tests out of release builds; define the constant in your
test configuration alongside your chosen runner (e.g. `NUnit` + `NUnit3TestAdapter`).

## Item tests

Catalog items get the same treatment for their checks. Nest a `FUnitCatalogContext` in the
catalog, name the item once, and give each test a fixture file and the checks it expects to fail:

```csharp
#if FUNIT_ENABLED
[FUnitItemTests(nameof(Companies))]
public class CompaniesTests : FUnitCatalogContext
{
    [JsonFixture("Fixtures/companies_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [CsvFixture("Fixtures/companies_duplicate_id.csv")]
    [Fails(label: "ids should be unique")]
    public void DuplicateId_FailsUniqueness(ItemReport<CompanySchema> report) =>
        Assert.That(report[label: "ids should be unique"].Offenders, Has.Count.EqualTo(2));

    [FUnitItemTest]
    public void BlankRating_IsAllowed() =>
        Assert.That(Evaluate(Samples.Of(new CompanySchema { Id = "C1", CompanyRating = "" }))
            .Passed(label: "rating should be a percentage or blank"));
}
#endif
```

- The fixture attribute replaces the item's binding for that test, so a Parquet or database item
  is tested from a JSON or CSV file. Paths resolve against the source file. Stacked fixture
  attributes run the test once per file.
- Each format ships its fixture attribute: `[JsonFixture]` with Core, then `[CsvFixture]`,
  `[ExcelFixture("…", Sheet = "…")]` and `[ParquetFixture]` for row items, and `[XmlFixture]` for
  a single-value item, each in its format's extension package.
- `[Fails]` is the exact set of failures (none means nothing fails), `[Passes]` requires the check
  ran and passed, and `[Skips]` requires it was skipped. Built-in checks are named through
  `BuiltinChecks` constants, and only the ones the item runs are evaluated: "should exist", which
  every item runs unless it opts out with `.WithoutCheckExists()`, and the ones it declares
  (`.CheckConformsToSchema()`, …). A label that matches no check fails with "did you mean …?".
- A fixture that doesn't load (a mistyped path, malformed content, a missing column) fails its
  test, naming the fixture path and the load error, whatever the outcome attributes say. On an
  item that runs "should exist", that check fails first, so the test declares
  `[Fails(label: BuiltinChecks.ShouldExist)]`. On an item that opted out, a test that expects
  it declares `[FailsToLoad]`, optionally with
  `messageContaining: "…"` to match part of the load error; a `[FailsToLoad]` test whose fixture
  loads fails. Only that test fails: the rest of the class still runs. The report says the same
  thing as `report.Loaded` and `report.LoadError`.
- Analyzers catch mistakes at build time, each with a code fix: an unknown label (FU200; the fix
  also updates every test naming a reworded check), a check no test fails (FU201, warning), a
  fixture format that can't hold the item, such as `[CsvFixture]` on a nested schema (FU202), and
  a method that silently isn't a test or whose attributes are ignored (FU203–FU205), and a
  `[FailsToLoad]` test that expects a declared check to fail or pass (FU207). They stay
  quiet for an item whose checks come from a helper method or a non-constant label; the test run
  still catches those. A format extension declares what its fixture holds with `[FixtureHolds]`.
- Every check runs at full depth on a fresh catalog: no check timings, no check cache, no
  configuration overrides.
- `Samples.FromFixture<TRow>(new JsonFixtureAttribute("…")).Append(…).Change(…)` builds in-memory
  rows from a fixture for `Evaluate(…)`.
- `Evaluate(rows)` judges in-memory rows, which have no storage to inspect, so its report holds
  only the declared checks: naming a `BuiltinChecks` label there throws. Test the built-ins with a
  fixture attribute.
