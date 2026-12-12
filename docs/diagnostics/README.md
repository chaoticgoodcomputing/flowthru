# Flowthru Diagnostics

This directory documents the diagnostic IDs Flowthru emits: compile-time
analyzer and source-generator diagnostics, and the codes carried by
pre-flight and runtime error values. Each documented ID has its own page
(`FT____.md`, `FU___.md`, `FTS____.md`) describing what triggers it, why the
rule exists, the minimal fix, and any auto-fix available.

`docs/diagnostics/` is repo-internal: it is not ingested or served by the
website.

## Diagnostic taxonomy

Core uses the bare `FT` prefix with ranges by the phase in which a
diagnostic fires. The phase tells the reader what they were doing when it
fired, before they read the message.

| Range    | Phase                         | Where it comes from                                   | Audience                       | Default severity |
|----------|-------------------------------|-------------------------------------------------------|--------------------------------|------------------|
| `FT0xxx` | Compile time: algebra         | Analyzers over `Flowthru.Prelude` and closed sums     | All contributors               | Error            |
| `FT1xxx` | Compile time: authoring       | Analyzers and source generators, one hundred per area | Flow, Catalog and Extension Developers | Error    |
| `FT2xxx` | Composition and wiring        | Flow-graph rules (single producer, type alignment, schema/format fit) | Flow Developers, host integrators | Error |
| `FT3xxx` | Pre-flight                    | `PreFlightError` values, reported before any step runs | Flow and Catalog Developers    | Error            |
| `FT4xxx` | Runtime                       | `RuntimeError` values, reported while steps run       | Flow and Catalog Developers    | Error            |
| `FT5xxx` | Compile time: warnings        | Discipline and safety analyzers (fail-as-value, secrets, FUnit context) | Core contributors, all developers | Warning |

`FT1xxx` is split into areas of one hundred IDs each:

| Sub-range | Area                 | Category            |
|-----------|----------------------|---------------------|
| `FT10xx`  | Schemas              | `Flowthru.Schema`   |
| `FT11xx`  | Steps                | `Flowthru.Step`     |
| `FT12xx`  | Storage and formats  | `Flowthru.Storage`  |
| `FT13xx`  | Step extensions      | `Flowthru.Step`     |
| `FT14xx`  | Catalog items, checks and observations | `Flowthru.Catalog` |

Other prefixes:

| Prefix          | Owner                                  | Notes |
|-----------------|----------------------------------------|-------|
| `FU0xx`–`FU2xx` | FUnit analyzers (`Flowthru.FUnit.SourceGenerators`) | `FU0xx` step-test coverage and guards, `FU1xx` stub registration, `FU2xx` item tests. Mostly warnings: FUnit is opt-in. |
| `FTS____`       | Core diagnostic suppressors            | Hide a compiler diagnostic Flowthru proves wrong (`FTS0001` hides `CS8509` on complete closed-sum switches). |
| `FT<suffix>____` | Extensions (`FTPY`, `FTGS`, `FTDDB`, …) | Each extension owns a prefix and numbers within it using the ranges above; see [src/extensions/CONTRIBUTING.md](/src/extensions/CONTRIBUTING.md#diagnostic-id-namespaces). |

## Conventions

- **One ID, one rule.** Diagnostic IDs are stable identifiers; once
  published, an ID never changes meaning. New rules get new IDs in the
  appropriate range.
- **Severity defaults are by range.** Per-diagnostic overrides are the
  exception (an `FT1xxx` that only warns, like FT1002, says why in its
  description).
- **Every compile-time diagnostic ships with a code fix** (see
  [src/core/CONTRIBUTING.md](/src/core/CONTRIBUTING.md#source-generators-and-code-fixes)).
  A page's "Auto-fix" section names it, or says why a rule has none.
- **Every new ID gets a page.** When you add a diagnostic, add its page here
  in the same change. Nothing enforces this yet; older IDs without a page
  are marked "no page yet" below.
- **Analyzer release tracking.** New analyzer rules are also listed in the
  project's `AnalyzerReleases.Unshipped.md`.

## Declarations the analyzers read

The catalog analyzers ([FT1102](./FT1102.md), [FT1414](./FT1414.md),
[FT1415](./FT1415.md), [FT1417](./FT1417.md), [FT1419](./FT1419.md),
[FT1425](./FT1425.md), [FT1426](./FT1426.md)) judge an item by reading its declaration. They read:

- an anchor chain written inline: `Declare(Item.Of<T>("Orders")…)`;
- a chain built by a helper in the same project, when the helper's body is the
  chain itself: an expression-bodied method or property
  (`=> Item.Of<T>(label).ReadOnly()`), or one whose body is a single
  `return`. The helper may start the chain (`Declare(Raw("Orders").Bind(…))`),
  be called on another type (`Anchors.Raw("Orders")`) or on the anchor as an
  extension method (`Item.Of<T>("Orders").Audited()`), take the anchor as a
  parameter, and call other helpers, up to eight deep;
- a catalog in another project, through the attribute Flowthru's source
  generator records on that project's assembly for every declaration it can
  read the same way.

They don't read an anchor held in a field, a local or an auto-property; a
helper with other statements before its `return`, or several returns; a
helper they can't tell from its overloads by name and argument count; a
virtual, abstract or overriding helper; or a helper compiled in another
assembly. Those items are judged later: by hermetic pre-flight, or when the
view or the catalog runs, as each page says.

## Per-page format

```markdown
# FTxxxx — Short title

**Severity:** Error | Warning | Info | Suppression
**Category:** Algebra | Schema | Step | Storage | Catalog | Pre-flight | Runtime | Test

## What triggers this

(The code shape, or the run-time situation, that produces the diagnostic.)

## Why this rule exists

(The invariant being enforced and the failure mode the rule prevents.)

## How to fix

(Concrete code-level guidance. Show before/after if useful.)

## Auto-fix

(The code fix and what it does, or "None" with the reason.)

## Related diagnostics

(Links to siblings and related rules.)
```

## Currently active IDs

Core and FUnit IDs. Extension IDs are documented with their extension.

| ID | Title | Page |
|----|-------|------|
| FT0001 | Switch over closed sum is missing a case | [FT0001](./FT0001.md) |
| FT1001 | FlowthruSchema type must be partial | [FT1001](./FT1001.md) |
| FT1002 | Conflicting manual schema interface | [FT1002](./FT1002.md) |
| FT1003 | FlowthruColumn backing type must be a recognized scalar | [FT1003](./FT1003.md) |
| FT1004 | FlowthruColumn declarations disagree on backing type | [FT1004](./FT1004.md) |
| FT1005 | Item schema property is mutable | [FT1005](./FT1005.md) |
| FT1006 | FlowthruColumn declarations disagree on Definition | [FT1006](./FT1006.md) |
| FT1101 | Step factory class missing [FlowthruStep] attribute | [FT1101](./FT1101.md) |
| FT1102 | Read-only catalog item used as step output | [FT1102](./FT1102.md) |
| FT1201 | Format claims to stream but materialises its input | [FT1201](./FT1201.md) |
| FT1301 | Step extension misses minimum container support | [FT1301](./FT1301.md) |
| FT1303 | Step extension capability/marshaller mismatch | [FT1303](./FT1303.md) |
| FT1401 | Single-value Check on a row item | [FT1401](./FT1401.md) |
| FT1402 | Dataset check on a pre-flight sample | [FT1402](./FT1402.md) |
| FT1403 | Write timing on a read-only item | [FT1403](./FT1403.md) |
| FT1404 | Resource check outside pre-flight | [FT1404](./FT1404.md) |
| FT1405 | Check label passed positionally | [FT1405](./FT1405.md) |
| FT1406 | Item label is not a valid configuration key | [FT1406](./FT1406.md) |
| FT1407 | Built-in check at a timing it can't run at | [FT1407](./FT1407.md) |
| FT1408 | Observation at a timing it can't run at | [FT1408](./FT1408.md) |
| FT1409 | Grouped check's at: can't be narrowed by its group's | [FT1409](./FT1409.md) |
| FT1410 | Item declared without .Bind in a strict catalog | [FT1410](./FT1410.md) |
| FT1411 | Catalog item doc comment is not well-formed XML | [FT1411](./FT1411.md) |
| FT1412 | Environment case has no public parameterless constructor | [FT1412](./FT1412.md) |
| FT1413 | Environment case is not sealed | [FT1413](./FT1413.md) |
| FT1414 | Capability view on an item whose declaration doesn't opt in | [FT1414](./FT1414.md) |
| FT1415 | Write-only catalog item used as step input | [FT1415](./FT1415.md) |
| FT1416 | `.Constrain(…)` is replaced by constraints and opt-ins | [FT1416](./FT1416.md) |
| FT1417 | Capability opt-in declared after `.Bind(…)` | [FT1417](./FT1417.md) |
| FT1418 | Removed `StorageTraits` member | [FT1418](./FT1418.md) |
| FT1419 | Recorded metadata item isn't declared `.Persistent()` | [FT1419](./FT1419.md) |
| FT1420 | `BindRecordedMetadata` override returns an untyped binding | [FT1420](./FT1420.md) |
| FT1421 | `.AtPath(…)` given a relative path | [FT1421](./FT1421.md) |
| FT1422 | The data root is replaced by named roots | [FT1422](./FT1422.md) |
| FT1425 | Step output whose binding can only be read | [FT1425](./FT1425.md) |
| FT1426 | Item declaration binds twice | [FT1426](./FT1426.md) |
| FT1427 | .CheckExists() is on by default | [FT1427](./FT1427.md) |
| FT1428 | Explicit at: restates the Auto timings | [FT1428](./FT1428.md) |
| FT2001 | Single-producer invariant violated | no page yet |
| FT2002 | Step type alignment violated | no page yet |
| FT2010 | Schema property uses a set type that may not round-trip | no page yet |
| FT3001 | Pre-flight: duplicate producer | no page yet |
| FT3002 | Pre-flight: circular dependency | no page yet |
| FT3003 | Pre-flight: missing input | no page yet |
| FT3004 | Pre-flight: schema drift | no page yet |
| FT3005 | Pre-flight: inspection failed | no page yet |
| FT3006 | Pre-flight: registration check failed | no page yet |
| FT3007 | Pre-flight: duplicate label | [FT3007](./FT3007.md) |
| FT3008 | Pre-flight: bulk transfer rung unavailable | no page yet |
| FT3009 | Pre-flight: item check failed | [FT3009](./FT3009.md) |
| FT3010 | Pre-flight: item constraint unsatisfied | [FT3010](./FT3010.md) |
| FT3011 | Pre-flight: item binding failed | [FT3011](./FT3011.md) |
| FT3012 | Pre-flight: unknown environment | [FT3012](./FT3012.md) |
| FT3013 | Pre-flight: read-only item written | [FT3013](./FT3013.md) |
| FT3014 | Pre-flight: cache manifest refused | [FT3014](./FT3014.md) |
| FT3015 | Pre-flight: check timing a step can't honor | [FT3015](./FT3015.md) |
| FT3016 | Pre-flight: a selector matches nothing | [FT3016](./FT3016.md) |
| FT3017 | Pre-flight: a configuration override reaches nothing | [FT3017](./FT3017.md) |
| FT3018 | Pre-flight: a configured root names no root | [FT3018](./FT3018.md) |
| FT3019 | Pre-flight: a root isn't bound | [FT3019](./FT3019.md) |
| FT3020 | Pre-flight: recorded state needs `flowthru migrate` | [FT3020](./FT3020.md) |
| FT3021 | Pre-flight: recorded metadata refused | [FT3021](./FT3021.md) |
| FT3022 | Pre-flight: a staging item can't be published | [FT3022](./FT3022.md) |
| FT3023 | Pre-flight: a transient item can't be cleared | [FT3023](./FT3023.md) |
| FT3024 | Pre-flight: creating what an item needs failed | [FT3024](./FT3024.md) |
| FT3025 | Pre-flight: staged and direct writes on one single-writer store | [FT3025](./FT3025.md) |
| FT3030 | Pre-flight: the state lock is held | [FT3030](./FT3030.md) |
| FT3031 | Pre-flight: the state store can't hold a lock | [FT3031](./FT3031.md) |
| FT3032 | Pre-flight: the state lock record couldn't be used | [FT3032](./FT3032.md) |
| FT3033 | Pre-flight: recorded metadata isn't declared `.Persistent()` | [FT3033](./FT3033.md) |
| FT3034 | Pre-flight: the state store can't keep Flowthru's state here | [FT3034](./FT3034.md) |
| FT3040 | Pre-flight: the state store ignores conditional writes | [FT3040](./FT3040.md) |
| FT4001 | Runtime: external failure | no page yet |
| FT4002 | Runtime: step failed | no page yet |
| FT4003 | Runtime: cancelled | no page yet |
| FT4004 | Runtime: invariant violated | no page yet |
| FT4005 | Runtime: schema mismatch | no page yet |
| FT4006 | Runtime: constraint violated | no page yet |
| FT4007 | Runtime: item check failed | [FT4007](./FT4007.md) |
| FT4008 | Runtime: a step it depends on failed | [FT4008](./FT4008.md) |
| FT4011 | Runtime: the state lock was lost | [FT4011](./FT4011.md) |
| FT5001 | FUnit context registered no fixtures | no page yet |
| FT5002 | Throw inside a method with an IO/Eff return value | no page yet |
| FT5003 | SecretText.Reveal() in a log, interpolation or format position | no page yet |
| FTS0001 | Complete switch over a closed sum (suppresses CS8509) | [FTS0001](./FTS0001.md) |
| FU001 | [FlowthruStep] class has no [FUnitStepTest] coverage | no page yet |
| FU002 | FUnitContext subclass not guarded by #if FUNIT_ENABLED | no page yet |
| FU100 | [FUnitStepTest] step has an unregistered service dependency | no page yet |
| FU200 | Unknown check or observation label | [FU200](./FU200.md) |
| FU201 | Check no test fails | [FU201](./FU201.md) |
| FU202 | Fixture format can't hold the item | [FU202](./FU202.md) |
| FU203 | Item-test method is not a test | [FU203](./FU203.md) |
| FU204 | Inline item test ignores its fixtures | [FU204](./FU204.md) |
| FU205 | Inline item test ignores outcome attributes | [FU205](./FU205.md) |
| FU206 | Fixture test signature FUnit can't call | [FU206](./FU206.md) |
| FU207 | Outcome can't hold on a fixture that doesn't load | [FU207](./FU207.md) |
