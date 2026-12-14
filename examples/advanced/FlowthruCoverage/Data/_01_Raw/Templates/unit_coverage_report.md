<!--
Template for the unit coverage report. Placeholders of the form
double-open-brace-NAME-double-close-brace are substituted at pipeline time by
BuildUnitCoverageReportStep. Edit this file to change agent instructions or
report structure without touching pipeline source code.

Token names available (all substitute to literal markdown — the data blocks
bring their own formatting; the counts are bare integer strings):

  report_header         — the run's warnings, then a table: run id, commit and
                          dirty flag, collection time, coverage tool and
                          settings hash, gated tiers, tests not run, contract
                          verdict, declared skips, accepted empty reports
  threshold_pct         — coverage threshold percentage (integer)
  total_libraries       — measured libraries in the scoreboard
  failing_count         — measured libraries below the unit threshold, or with
                          no unit entry
  quick_wins_count      — methods other tests cover to the threshold whose unit
                          coverage is below it
  cold_spots_count      — methods whose combined coverage is below the threshold
  scoreboard_table      — markdown table of every measured library
  not_measured_section  — libraries, kinds of coverage and files not measured
  drilldown_sections    — H3 sections, one per library below the unit threshold
  cold_spots_sections   — H4 sections, one per library with cold spots
  quick_wins_sections   — H4 sections, one per library with quick wins
  exclusions_appendix   — coverage settings, what each rule removed, and the
                          line and branch rules

Unknown tokens are left untouched in the rendered report. Token names not used
in the template are silently dropped from substitution.
-->

# Unit Coverage Gap Closure

{{report_header}}

You are an agent assigned to close unit-test coverage gaps in this codebase.
This report is the canonical work queue. **{{failing_count}}** of
**{{total_libraries}}** measured libraries are below the **{{threshold_pct}}%**
unit-coverage threshold: **{{cold_spots_count}}** methods are cold spots,
**{{quick_wins_count}}** are quick wins.

## What the numbers mean

- A **coverable line** is a line of a library's source that the coverage
  tool instrumented in at least one run. A file compiled into several assemblies
  counts once, under the library that owns it.
- **Unit**: the library's own test project (the one that declares the library
  as its target) ran the line. **Integration**: an example ran it. **Peer**:
  any other test project ran it. **Combined**: any of them did.
- A percent is covered lines ÷ coverable lines, to one decimal. A line is
  covered or not; the tool does not count how often it ran. Branch percents
  count the branches the tool found on those lines (its rules are in the
  appendix); the combined branch figure takes the best single run per line,
  so it is a lower bound.
- **—** means *not measured*: no run could have observed it (no unit test
  project, no examples, or no report instrumented the library). It is never
  0%. Excluded files are listed in the appendix, not counted as uncovered.

## Your task

1. **Pick a library that no other agent is working on.** Library ownership is
   the unit of parallelism — each library has its own
   `tests/{src-dir}/{Library}.Tests/` project, so two agents working different
   libraries can't collide.
2. **Work cold spots first.** A cold spot is a method most of whose lines no
   test or example runs: we don't know whether that code works. Start with the
   simplest meaningful path; expand outward as you build a mental model of the
   method.
3. **Then move to quick wins.** Quick-win methods are run by examples or other
   test projects today, so we know they execute; the library's own tests don't
   reach them. Find the caller (`grep` the method name across `examples/` and
   `tests/`), understand the intended usage, then assert on it.

## Test conventions

- Tests live in `tests/{src-dir}/{Library}.Tests/`, mirroring the library's
  directory layout (one `{Class}Tests.cs` per source class).
- Framework: **NUnit** — `[TestFixture]`, `[Test]`, `Assert.That(actual, Is.EqualTo(expected))`.
- Naming: `Method_Scenario_ExpectedBehavior` (e.g.
  `Build_WhenEmptyInput_ReturnsEmptySequence`).
- Assert on **observable behavior**, not implementation details. Prefer
  constructing real objects to mocking them.
- One behavior per test; multiple tests per method are fine.

## Acceptance

A method is resolved when:
- `dotnet test tests/{src-dir}/{Library}.Tests/{Library}.Tests.csproj` passes.
- The test asserts on observable behavior of the method.
- Re-running `FlowthruCoverage` on a fresh coverage run lifts the method's
  unit coverage to the threshold, so it leaves this checklist.

## Coordination

The checklist is regenerated each pipeline run. To avoid stepping on other
agents:

- Claim work by library, not by individual method — the per-library test
  project is the smallest unit that can be safely owned end-to-end.
- If you finish a library before the queue is empty, claim another failing
  library from the scoreboard; don't reach into someone else's.
- Don't modify production code beyond what's strictly needed for testability
  (e.g. adding `InternalsVisibleTo` for a test project is fine; changing a
  private method to public is not).

---

## Scoreboard

Every measured library, least unit-covered first. Libraries marked `✓` meet
the unit threshold; *Lines to threshold* is how many more lines its own tests
must run to get there.

{{scoreboard_table}}

## Not measured

{{not_measured_section}}

## Drill-down

Directories and files below the unit threshold within failing libraries (top
10 each, ranked by lines needed to reach it). The directory or file with the
biggest gap is where each unit test moves the library's figure most.

{{drilldown_sections}}

## Method checklist

### Cold spots ({{cold_spots_count}})

Methods whose combined coverage is below the threshold, least covered first,
then most uncovered lines. **Highest priority.**

{{cold_spots_sections}}

### Quick wins ({{quick_wins_count}})

Methods other runs cover to the threshold but the library's own tests don't,
lowest unit coverage first. Pick these up after cold spots are clear.

{{quick_wins_sections}}

---

## Appendix: exclusions and accounting

{{exclusions_appendix}}
