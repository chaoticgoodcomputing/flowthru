# Contributing to Flowthru Examples

This document is for developers writing **on top of Flowthru** — Flow Developers and Catalog Developers building ETL workflows, both in this repo's `examples/` projects and (the same audience) in their own downstream projects.

**Audience scope:** what a downstream user would know. Nothing here should require knowledge of Flowthru's internal implementation. If a term used here isn't defined in this document's glossary, treat that as a signal that the public API surface is leaking internal context — file an issue.

See [/CONTRIBUTING.md](/CONTRIBUTING.md) for cross-cutting design rules (the three error phases, decision rules for where validation belongs) that apply to all contributors. See [/docs/CONTRIBUTING.md](/docs/CONTRIBUTING.md) for documentation tone and the Diátaxis framework — both inform the example-structure rules below.

## What Examples Are For

Examples are the primary on-ramp for new Flowthru users. They serve as documentation-by-example and as templates that downstream users clone, rename, and modify.

The target reader is someone evaluating Flowthru: "I'm interested, but my stack is Python / databases / <X> — how would Flowthru cover me?" Their entry point is `examples/starter/`. Once they're convinced, they reach for `examples/advanced/` to answer "how do I do `<specific pattern>`?"

## Starter vs Advanced (Diátaxis split)

The split mirrors the Diátaxis quadrants documented in [/docs/CONTRIBUTING.md](/docs/CONTRIBUTING.md):

- **`examples/starter/`** — *tutorials.* A single Flowthru concept demonstrated end-to-end in a runnable project. Answers "where do I start?" Each starter should be cloneable: copy the directory, rename the project, modify. No reference to repo-internal paths, no shared infrastructure, no assumptions only valid inside Flowthru's own repo.
- **`examples/advanced/`** — *how-to-guides.* A composition of multiple concepts or a non-default pattern (DI, distributed, GraphQL, Python interop, environment-based catalogs, library/harness). Answers "how do I do X?" Less templatable; assumes the reader has worked through the relevant starters and is building toward a specific production shape.

## Directory Layout

An example has two directories, `src/` and `data/`, so no data file sits among the source. Each .NET project is a directory in `src/`, named after the project:

```
Spaceflights/
├── README.md
├── Spaceflights.slnx
├── Directory.Packages.props
├── src/
│   └── Spaceflights/     # Spaceflights.csproj, Program.cs, appsettings.json
│       ├── Catalogs/     # the Catalog Developer's side: the Catalog and its Schemas
│       └── Flows/        # the Flow Developer's side: Flows and their Steps
└── data/                 # files only: committed raw inputs, and everything a run writes
```

- **The run command is `dotnet run --project src/<Name>`**, from the example's root directory. `dotnet run` can't find a project through the solution file. The `.csproj` sets `RunWorkingDirectory` to the example's root, so `dotnet run` inside `src/<Name>/` does the same thing. `dotnet build` and `dotnet test` work from the root through the `.slnx`.
- **An example with several projects** has a directory in `src/` for each (`src/SpaceflightsDistributed/`, `src/SpaceflightsDistributed.Reporting/`), all sharing the one `data/`. List the runnable project first in the `.slnx`.
- **Everything a run writes goes in `data/`**: step outputs, and under `.flowthru/` Flowthru's state and the run metadata (`.flowthru/Metadata/`). `Program.cs` binds `LocalRoot.Data` to it and puts the cache manifest and recorded metadata on that root. `.gitignore` ignores all of it but the raw inputs and the `.gitkeep` files.
- **Data category directories are named `NN_<Name>` in `data/`** (`data/01_Raw/`), with files directly inside, and `_NN_<Name>` in the project's C# `Catalogs/`, where they are also namespaces and can't start with a digit. A Catalog Item's path uses the first: `.At("01_Raw/companies.csv")`.
- **The `data/` directories are committed**, with a `.gitkeep` in each `data/NN_<Name>/`: one for every category in the C# `Catalogs/`, whether or not a run writes to it. A starter has all eight, even those its Catalog doesn't use, except `Minimal` and `SimpleEffectsExample`.
- **`starter/Minimal` has no layers.** It has the same `src/` and `data/`, but one `Catalog.cs`, one `Schemas/` directory, and its files directly in `data/`, so it stays the smallest project that works.
- **FUnit fixtures stay beside the C#**, in `src/<Name>/Catalogs/_NN_<Name>/Fixtures/`. They are test inputs, and the attributes that load them find them relative to the source file.
- **An example is sealed.** Its directory, copied into an empty repository, runs with the command above. Nothing in it refers to a path outside it, and `Directory.Packages.props` names a real Flowthru version rather than a placeholder. `Example_CopiedOutOfTheRepo_Runs` (Flowthru.Tests.Packaging) checks this; add each new example to it.
- **No data file in a starter is named after it.** `dotnet new` also replaces the starter's name in lowercase inside files, but doesn't rename such a file, so the Catalog Item's path would stop matching it. That's why `Iris` reads `flowers.json`. `Starter_ScaffoldedUnderAnotherName_Runs` (Flowthru.Tests.Packaging) checks this.
- **The example directory's name never changes**, because people link to it.

**Scripts an example ships** go in its project, in `src/<Name>/scripts/`.

## Per-Example Requirements

Every example project in `starter/` and `advanced/` must include:

1. **A README** that conforms to [§ README Standards](#readme-standards).
2. **A Mermaid diagram of the example's Flow(s)**, output via the [`Flowthru.Extensions.Metadata.Mermaid`](/src/extensions/Flowthru.Extensions.Metadata.Mermaid/) extension, registered in `Program.cs`'s metadata configuration. The diagram is auto-managed by `nx run examples:sync-readmes` ([scripts/update-example-readmes.mjs](/scripts/update-example-readmes.mjs)): the target invokes `dotnet run -- --dry-run` per example to refresh `data/.flowthru/Metadata/dag-merged.md`, then splices the contents between paired markers in the README:

   ```markdown
   <!-- flowthru:mermaid:start -->
   ```mermaid
   …generated content…
   ```
   <!-- flowthru:mermaid:end -->
   ```

   Authors preserve the marker pair; everything between them is owned by the target. READMEs without the marker pair get one appended at EOF; missing READMEs are scaffolded as `# {ProjectName}` plus the marker block. Examples whose `--dry-run` requires live infra (e.g. Testcontainers) are skipped with a warning — re-run the target after the infra is up, or accept that the diagram only refreshes during full runs.

   The same target also manages a filetree breadcrumb under `<!-- flowthru:filetree:start -->` / `<!-- flowthru:filetree:end -->` markers. The block contains a plain-fenced ASCII tree of the example directory — its job is to anchor the mermaid diagram onto the filesystem, not to stand alone as documentation:

   ```markdown
   <!-- flowthru:filetree:start -->
   ```
   ExampleName/
   ├── data/
   │   …
   └── src/
       └── ExampleName/
           ├── Program.cs  # entry point
           …
   ```
   <!-- flowthru:filetree:end -->
   ```

   Pruning rules: at each project-boundary directory (the example root, plus any nested dir containing a `.csproj`), only `Program.cs` survives among files — it carries a fixed `# entry point` annotation. Inside `Catalogs/`, the dotted-segment catalog plumbing (`Catalog.cs`, `Catalog.<Category>.cs`, `Catalog.<X>.<Y>.cs`) is stripped, and the `_NN_<name>` category subdirs are elided to the first and last only (with `...` between). Inside each `Flows/<FlowName>/` directory, the matching `<FlowName>Flow.cs` registration file is stripped. The tree carries no other inline annotations — Schemas and Steps speak for themselves; if you need prose, write it outside the marker block.

   Hand-authored `## File Structure` / `## Project Structure` blocks present at first sync are migrated in place into marker-wrapped auto-managed blocks; any annotations inside the original fence are dropped — see the marker as a contract that the section's content is now generated.

## Logging from Steps

Steps that want to emit log lines declare `ILogger` (non-generic) as a parameter on their `Create()` factory:

```csharp
[FlowthruStep]
public static class PreprocessCompaniesStep
{
  public static Func<IEnumerable<CompanySchema>, IEnumerable<PreprocessedCompanySchema>> Create(
    ILogger logger)
  {
    return input =>
    {
      var rows = input.ToList();
      var processed = rows.Select(Parse).Where(item => item != null).Cast<PreprocessedCompanySchema>().ToList();
      var dropped = rows.Count - processed.Count;
      if (dropped > 0)
      {
        logger.LogWarning("Dropped {Count} rows with invalid rating percentages", dropped);
      }
      return processed;
    };
  }
}
```

The `[FlowthruStep]` source generator recognises interface-typed `Create()` parameters as service dependencies, so no other wiring is required — `AddFlowthru` registers a singleton `ILogger` resolved as `loggerFactory.CreateLogger("Flowthru")`, and the engine and every step share that single logger identity under the category `Flowthru`. Flow factories resolve it like any other DI dependency:

```csharp
b.RegisterFlow<MyCatalog, ILogger>(
  "main",
  (catalog, logger) => FlowBuilder.CreateFlow("main", p =>
    p.AddStep<TIn, TOut>(
      "preprocess",
      PreprocessCompaniesStep.Create(logger),
      catalog.RawCompanies,
      catalog.PreprocessedCompanies))
);
```

The convention is *declare when useful*, not *declare always*. Pure-transform steps that have no events worth narrating leave `Create()` parameterless — adding `ILogger` everywhere just to satisfy a rule produces noise, not signal.

Hosts wire logging the standard .NET way:

```csharp
services.AddLogging(b => b.AddConsole());
services.AddFlowthru(b => { /* ... */ });
```

Without `AddLogging()`, the logger resolves to a `NullLogger` via `AddFlowthru`'s `TryAdd<NullLoggerFactory>` fallback and calls are silently dropped. Engine internals (`FlowthruService`, `ParallelFlowScheduler`) follow the same convention and render their lifecycle lines through the same shared `ILogger`.

**Per-step categorization (opt-in).** The default collapses every Flowthru log into one `"Flowthru"` category — engine and steps are indistinguishable in the log stream. Hosts that want per-step filtering in `appsettings.json` take `ILoggerFactory` in `Create()` and build a categorized logger themselves:

```csharp
public static Func<...> Create(ILoggerFactory loggerFactory)
{
  var logger = loggerFactory.CreateLogger(typeof(PreprocessCompaniesStep).FullName!);
  // ...
}
```

This is the escape hatch, not the default — most flows are fine with the single shared category.

The full rationale is recorded in the architecture decision records under [`src/core/docs/adr/`](/src/core/docs/adr).

## Built-in Checks on Catalog Items

Every Catalog Item runs "should exist" without declaring it: an Item a Flow reads but doesn't write fails pre-flight when its data or configuration section is missing. Examples don't declare `.CheckExists()` (FT1427 warns about it). The other built-in checks are opt-in, and examples declare them so each one shows the pre-flight behaviour a downstream project should copy:

- **Inputs** (Items no Flow writes: raw datasets, templates, HTTP/GQL sources) declare `.CheckConformsToSchema()`, so a dropped column fails pre-flight.
- **Configuration Items** declare nothing: "should exist" already fails pre-flight on a missing `appsettings` section.
- **Outputs to a database or remote store** (EF Core tables, S3) declare `.CheckWriteTarget()`. Its probe has side effects and, for EF Core, also checks the table's columns against the entity. Local file outputs leave it off unless the example is about it.
- `.CheckEveryRowDeserializes()` reads every row, so it runs only at `--validation-depth deep` or on demand; declare it where an example demonstrates that depth.
- An input another system writes after the run starts opts out with `.WithoutCheckExists()`.

```csharp
public IItem<IEnumerable<CompanySchema>> Companies =>
  Declare(Item.Of<IEnumerable<CompanySchema>>("Companies")
    .CheckConformsToSchema()
    .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/companies.csv")));
```

To run a check at its derived timings and on demand too, write `at: CheckAt.Auto | CheckAt.OnDemand`: `Auto` adds to the timings beside it.

## README Standards

Every example README follows a three-section skeleton: `## Getting Started`, `## Concepts`, `## Structure`. Structural conformance is enforced by the README meta-test (see [§ Meta-test scope](#meta-test-scope)); deviations fail the build.

### Title and lead-in

```markdown
# <ProjectName> <Starter|Advanced>

> [!NOTE]
> How do I <the question this example answers>?

This project demonstrates <one-sentence declarative paraphrase of the answer>.

This project:
- <one bulleted broad stroke per major piece of pipeline behavior>
- <...>

<Scope boundary + audience contract — non-vanilla only.>
<Acknowledgement, if the Flow structure derives from an external source.>
```

The lead-in has four subsections:

1. **The question.** The `[!NOTE]` callout — the literal question this example answers, written in [Diátaxis](/docs/CONTRIBUTING.md) form. Starters answer *learning* questions ("How do I get started with `<X>` in Flowthru?"); advanced answer *working* questions ("How do I `<specific pattern>`?"). If you can't write the question in one sentence, the example is doing too much.
2. **The short answer.** One declarative sentence beginning `This project demonstrates …` that paraphrases the question into the answer. Useful for skimmers who want a one-line confirmation before deciding whether to keep reading.
3. **The overview.** A bulleted list beginning `This project:` — one bullet per broad stroke of pipeline behavior (typically one bullet per Flow, plus any structural-shape callout like "exercises all eight Data categories"). Scannable; tells the reader what the example *does* without prose density.
4. **The acknowledgement** (optional). One sentence at the end of the lead-in if the Flow structure derives from an external source — see **Acknowledgement** below.

**Scope boundary.** A hard rule: **everything in `starter/` is a template**, and **nothing in `advanced/` is a template**. Starters get scaffolded via `dotnet new` from `.template.config/template.json` and must remain cloneable. Advanced examples are reference-only — they exist to be read, not copied. Starters (vanilla or extension) omit the scope-boundary sentence — the tier already conveys "template," and template-enumeration guidance lives in central onboarding docs. Advanced examples include a scope-boundary sentence; depth-probe advanced examples must include an explicit **"not a template"** warning, since the risk of readers cloning them is highest.

**Audience contract.** Names who this is written for. Vanilla starters omit this — "no Flowthru background assumed" is implicit. Extension starters and advanced examples state assumed reading:

- *Extension starter:* "assumes you've worked through `<vanilla starter>`."
- *Advanced:* "assumes you've worked through `<starter A>` and `<starter B>`."

**Avoid negative-space sentences.** Don't list what the example *doesn't* exercise ("no DI, no Python, no persistence — see…"). The tier (starter vs. advanced) and the audience contract already convey scope; "what isn't here" is noise.

**Acknowledgement.** If the *structure of the Flow* derives from a Kedro tutorial (or other external source), the final sentence of the lead-in must acknowledge the lineage and link to the source (e.g., [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)). The rule is structure-based, not dataset-based: `SpaceflightsPythonEFCore` acknowledges (Flow shape is Kedro-derived); `RetailDataSplitFlow` does not (Flow is original).

### `## Getting Started`

A minimal, copy-pasteable invocation block.

- **The run command** is `dotnet run --project src/<Name>`, from the example's root. Assume the reader is outside this monorepo: they may have just `dotnet new`'d a starter, or copied an example out.
- **Work that needs this monorepo** (`FlowthruCoverage`'s staging) comes after that command, and says where to run it.
- **Prerequisites** (Python 3.10+, `uv sync`, Docker for Testcontainers, etc.) go inline above the run block as one sentence per prereq. Do not introduce a separate `### Prerequisites` subsection.
- **What success looks like.** One sentence after the run block linking to the canonical output file(s).
- **Multi-flow or env-var-driven examples** document only first-time-reader invocations; defer the full surface to `--help` or a code link. Exception: when the invocations themselves are the concepts being demonstrated (e.g., `SpaceflightsHybridCatalog`'s `ASPNETCORE_ENVIRONMENT` toggle, or `SpaceflightsStagingSchema`'s `--dry-run` lifecycle), they may be enumerated explicitly here.

### `## Concepts`

Bulleted list. Each bullet names a pattern in bold and links to the file (or file + line range) that load-bears it. Soft cap of 8 bullets — exceeding 8 is a signal the example is doing too much.

Per-archetype rules:

- **Vanilla starter** (`Iris`, `Spaceflights`, `Minimal`). Each bullet = one Flowthru primitive (Step, Schema, Catalog, Catalog Item, Data category (except `Minimal`, which has none), FlowBuilder), linked to one concrete instance in this example.
- **Extension starter** (everything else under `starter/`). Each bullet = one piece of the extension's public surface that the example exercises. **Do not re-explain primitives** — the audience contract already said "you've done the vanilla starter." The Concepts section is a *conceptual diff* between this example and base Flowthru.
- **Interaction advanced** (`SpaceflightsHybridCatalog`, `SpaceflightsPythonEFCore`, `SpaceflightsStagingSchema`). Each bullet = one interaction point between concepts that already work on their own. Focus on what makes the combination non-obvious.
- **Depth-probe advanced** (`SpaceflightsEnhanced`, `FlowthruCoverage`). Each bullet = a pattern that emerges at scale. The Concepts section must repeat the **"not a template"** reminder from the lead-in — this is the section a casual reader will skim looking for code to copy.

### `## Structure`

Two sub-headers in order: `### Diagram` (mermaid marker pair) and `### Files` (filetree marker pair). Each may have an optional one-sentence prose intro above its marker pair; no required prose. Marker mechanics are defined in [§ Per-Example Requirements](#per-example-requirements).

### Linking

READMEs travel with their project: `dotnet new Flowthru.<X>` clones a starter's directory into a downstream user's repo, an advanced example can be copied out the same way, and the README has to keep resolving its links from that new location.

- **Intra-project links** (anywhere under `./`): use relative paths — they survive the move.
  ```markdown
  [Step](./src/Iris/Flows/DataEngineering/Steps/SplitAndEncodeStep.cs)
  ```
- **Cross-project links** (sibling examples, repo-level files): use absolute URLs to `chaoticgoodcomputing/flowthru` on GitHub — relative paths break after cloning.
  ```markdown
  [Iris](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/Iris)
  ```
- **External links** (Kedro, docs.microsoft.com, etc.): absolute URLs as usual.

### Vocabulary

README prose uses canonical Flowthru vocabulary as defined in the [Glossary](#glossary).

**Hard-banned in prose** (meta-tested): `node`, `task`, `operator`, `data layer`, `tier`, `DTO`, `repository`, `data source`.

**Soft-banned:** `pipeline` — allowed only when referring to the general data-engineering concept ("this is a typical ML training pipeline pattern"), banned in Flowthru-specific context ("this pipeline reads from CSV"). Use "Flow" in Flowthru-specific context.

**Exemptions.**

- Code blocks are exempt — embedded Python that uses `@node` keeps `@node` (it's the actual API surface).
- External-source acknowledgements are exempt — "modeled after the Kedro Spaceflights pipeline" is referring to Kedro's term for its own concept.
- Mermaid block contents are not prose.

**Embedded code.** Prefer file links over embedded snippets — source cannot lie; an embedded snippet can drift silently. When a snippet is unavoidable, the reviewer verifies it faithfully reflects current source. If the *source* itself uses non-canonical vocabulary, file a separate GitHub issue; do not silently rewrite it in the README.

### Meta-test scope

A README meta-test (target TBD; likely in a new `tests/examples/` project or as a `scripts/` check called by an NX target) asserts, per example:

- Title matches `# <ProjectName> <Starter|Advanced>` with the tier matching the parent directory.
- `> [!NOTE]` callout present immediately after the title.
- `## Getting Started`, `## Concepts`, `## Structure` headers present in that order; no other top-level `##` headers.
- `### Diagram` and `### Files` sub-headers present under `## Structure` in that order, each with its marker pair populated.
- Starters have a `.template.config/template.json`; advanced does not.
- Prose outside fenced code and outside marker pairs contains none of the hard-banned vocabulary tokens. Soft-banned `pipeline` produces a flagged-for-review list, not a hard failure.

## Project Naming

New example projects should be named for the concept or domain they demonstrate (`SpaceflightsDistributed`, `RetailDataSplitFlow`, `FlowthruCoverage`).

The `Kedro*` prefix on older projects is historical — they were direct ports of Kedro's tutorial set. Going forward, **drop the prefix**; Flowthru is differentiated enough from Kedro that the prefix is no longer load-bearing. Existing `Kedro*` projects will be renamed as part of a separate cleanup; the Kedro origin moves to a README acknowledgement.

## Local State

Flowthru writes per-project local state under `.flowthru/` — pre-flight Manifest snapshots, cache manifests, log archives, user preferences, and by default the recorded metadata. Every Flowthru project's `.gitignore` should include:

```
.flowthru/
```

The dot-prefix convention matches `.git/`, `.vscode/`, `.idea/`, etc. — anything under `.flowthru/` is Flowthru-owned and never belongs in version control.

Everything under `.flowthru/` is regenerable cache. Deleting the cache manifest (`.flowthru/cache.json`) costs one cold run: every step re-runs and every item is re-checked. Flowthru never writes over a manifest a newer Flowthru wrote, or one it can't read; it fails pre-flight with [FT3014](/docs/diagnostics/FT3014.md) instead.

**Durable state is the exception.** Flowthru records some state no run can regenerate: which checks each item's stored data failed: an `AfterWrite` check that couldn't be withheld, or one `flowthru check` ran (invalid-item marks). It lives in each catalog's *recorded metadata*, which defaults to `.flowthru/metadata.json`, inside the gitignored cache directory. A team that wants the state kept binds it somewhere that isn't gitignored, or that the whole team shares:

```csharp
// For every catalog that doesn't bind its own (the host):
flowthru.UseRecordedMetadataStorage(b => b.Json().OnLocal(LocalRoot.Data).At("state/metadata.json"));

// For one catalog (its Catalog Developer):
protected override IBinding<RecordedMetadata, object, IPersistentMedium>? BindRecordedMetadata(
  BindingBuilder<RecordedMetadata> b
) => b.Json().OnLocal(LocalRoot.Data).At("state/spaceflights-metadata.json");

// In the database the catalogs already use (its context calls modelBuilder.AddFlowthruState()):
flowthru.UseRecordedMetadataStorage(b => b.Json().Using<MyDb>().EFCoreDocument("metadata"));
```

Recorded metadata must outlive the run, so it is only ever bound to a store that persists: `b.Memory()` doesn't compile there, and a catalog item handed to `UseRecordedMetadataStorage(sp => …)` must be declared `.Persistent()` ([FT1419](/docs/diagnostics/FT1419.md), [FT3033](/docs/diagnostics/FT3033.md)).

Recorded metadata is versioned. After an upgrade changes its version, a run fails pre-flight with [FT3020](/docs/diagnostics/FT3020.md) until `flowthru migrate --apply` upgrades it; a newer or unreadable document fails with [FT3021](/docs/diagnostics/FT3021.md). See [Upgrading recorded state](/docs/guides/upgrading-to-bindings-and-checks.md#upgrading-recorded-state-with-flowthru-migrate).

## Glossary

### Roles

**Flow Developer**: The role that authors Flows — writing Steps, declaring Schemas, and assembling them via FlowBuilder. Analogous to a data analyst or data scientist: the focus is logical correctness of the transformations, not the framework's execution engine, scheduling, or caching.

**Responsibilities:**
- Write Steps as `[FlowthruStep]`-attributed `Create()` factories from input Schemas to output Schemas
- Declare Flows via `FlowBuilder.CreateFlow(name, builder => builder.AddStep<...>(...))` (the API currently uses `pipeline` as the param name; see [[DAG]] _Avoid_)
- Handle the "Transformation" portion of ETL

_Avoid_: pipeline developer, data engineer (the latter is the broader job title; Flow Developer is the Flowthru-specific role)

**Catalog Developer**: The role that builds and maintains Catalogs — defining the Catalog Items (data, configuration, and storage bindings) that Flow Developers consume by name. Insulates Flow Developers from *where* and *how* data is stored.

**Responsibilities:**
- Author Catalog classes and per-[[Data category]] partial files (`Catalog.{Category}.cs`)
- Declare Catalog Items with a [[Binding]] for every [[Environment]] (CSV, Excel, configuration sections, databases, etc.), and the [[Check|checks]] and [[Observation|observations]] that state what their data should be
- Test those checks with [[Item test|item tests]]
- Handle the "Extract" and "Load" portions of ETL — serializers, storage adapters, schema-format compatibility

_Avoid_: data engineer, ETL developer (Catalog Devs handle Extract and Load only; Transform is the Flow Developer's domain)

### Flow Developer Vocabulary

**Flow**: Flowthru's typed, validated implementation of a data pipeline — a DAG of Steps that produce and consume Catalog Items via Schemas. Declares its Catalog dependencies as type parameters (e.g., `RegisterFlow<MyCatalog>(...)` or `RegisterFlow<CatalogA, CatalogB>(...)`); a project may host many Flows that compose multiple Catalogs.
_Avoid_: workflow, job, pipeline (fine as the general data-engineering concept; in Flowthru-technical contexts use "Flow")

**Step**: A logical unit of work in a Flow. Like a Jupyter notebook cell with named inputs and named outputs — but composable into a type-validated DAG rather than constrained to a linear order.
_Avoid_: task, operator, node

**In-place view**: An Item seen as data an engine reads or writes where it lives, without its rows entering .NET: `catalog.Orders.InPlace()`. A DuckDB transform takes in-place views of its inputs and output, and `AddBulkTransfer(source.InPlace(), target.InPlace())` asks for a native transfer that fails pre-flight rather than falling back to streaming. The Item's checks still run: before a read in place on a separate read, and on a write in place either on a stage before it's published (when the binding stages the engine's write) or after it on a separate read. Needs an in-place [[Opt-in]] on the declaration; each operation needs a particular one, and FT1414 names it. A byte-addressable view also says how its bytes are encoded (`ByteEncoding`: Parquet, CSV, JSON, or opaque), as the binding's [[Format]] declares it, so an engine that reads only some encodings refuses an Item bound to another: a DuckDB transform needs Parquet in every environment it runs in (FTDDB3004).
_Avoid_: native view, raw view, byte view

**Staging item**: Where a write to an Item lands first, out of sight of the Item's readers: `catalog.Orders.Staging()`, labelled `Orders.Staging`. An Item declared `.Staged()` has one, its binding derived from the Item's (a file in a hidden `.staging` directory, a table in a `{schema}_staging` schema); `.Staged(b => …)` gives any binding instead, in another store or format. A Step that writes the Item writes its staging item instead, the [[Audit]] judges it there, and Flowthru [[Publish|publishes]] it to the Item. Read it, or hand an engine its in-place view (`catalog.Orders.Staging().InPlace()`), when a Step needs to; writing a staged Item through a view is a build error.
_Avoid_: scratch item, temp table, shadow item

**Audit**: The checks a [[Staging item]] runs on what was written to it: the Item's own checks, at their usual timings. An `AfterWrite` check that fails there fails the writing Step and marks the staging item invalid, keeping its data for inspection; the Item keeps its old data. There is no separate audit timing.
_Avoid_: audit timing (there is none: the checks keep their timings), gate

**Publish**: Making written data the Item's, after its checks passed: a [[Staging item]] is published to its Item by a step Flowthru adds after the writing Step (`Publish_Orders`), and a binding's own hidden staging publishes the same way inside one write. Flowthru picks how per pair, before the run: a rename in place, a native copy (an `INSERT … SELECT` inside one database, or a bulk export into a bulk import), or a copy through .NET; `--dry-run` and the run log say which.
_Avoid_: promote, commit, swap

**Discard**: What happens to staged data when the Step that wrote it fails: a hidden staged write is dropped, and a [[Staging item]] is marked invalid ("discarded") so it is never published.
_Avoid_: rollback (only some stores can roll back), abort

**Single-writer store**: A store that admits one writer at a time, such as a SQLite file. A Step's staged writes into it share one transaction that holds its only write lock until they [[Publish|publish]], so a Step stages every write into it or none; pre-flight refuses a Step that mixes them (FT3025). Stores that take concurrent writers (PostgreSQL) have no such rule.
_Avoid_: exclusive store, locked database

**Failed upstream**: The outcome of a Step that didn't run because a Step it depends on, directly or through others, failed (FT4008, naming the failed Steps). The run's other Steps still run. Distinct from Skipped, which means the Step was never due to run: a dry run, or a run stopped by `--stop-on-first-error`.
_Avoid_: skipped (for a dependent of a failure), cascaded failure

**Transient item**: An intermediate Item declared `.Transient()`: Flowthru clears it after a run that succeeds and keeps it after one that fails, for inspection. `.Transient()` is an [[Opt-in]], so it comes before `.Bind` and the compiler checks that every environment's binding can delete (a local file can; an in-memory Item can't, and needs no clearing).
_Avoid_: temp item, ephemeral item, scratch

**Wide vs narrow transform (Flow Developer)**: A classification of Step logic. A *narrow* transform produces each output row from one input row at a time (parse, filter, map) and is a natural fit for an ordinary C# Step; a *wide* transform (join, aggregate, global sort, dedup) must see all of its input before it can emit any output — the set-oriented work worth handing to an engine-side SQL Step when the data is large. The Extension Developer entry, [[Wide vs narrow transform (Extension Developer)]], draws the same line by streamability (a wide transform runs in O(input) rather than O(batch) memory) — the same transforms, described by what the *engine* must do rather than what the author must see.
_Avoid_: blocking step ("blocking" reads as thread semantics in .NET), shuffle (cluster vocabulary; Flowthru is single-node)

**Schema**: A typed contract for the shape of data flowing through a Flow, declared by both Steps (as their input/output types) and Catalog Items (as the data they hold). The compiler uses these declarations to verify connections at build time.
_Avoid_: type, model, DTO

**Catalog**: A named, typed registry of items — data and configuration alike — scoped to a particular concern. A project may host multiple Catalogs; Flows declare which they need, and Steps reference items by name (`catalog.Companies`) without knowing the actual backing (CSV file, config section, database, etc.).
_Avoid_: repository, data source

**Catalog Item**: A named, typed handle that binds a value — typically a Schema or collection of Schemas — to its [[Binding]] (CSV file, Excel sheet, config section, etc.). Steps reference Items by name (`catalog.Companies`); the framework loads or saves the value at the right time.
_Avoid_: node, slot

**DAG**: The graph structure of a Flow — directed (data flows one way), acyclic (no cycles), and bipartite between Steps and Items. Edges run only between Steps and Items (never Step-to-Step or Item-to-Item), so connecting two Steps requires routing through an intermediate Item.
_Avoid_: pipeline, workflow graph

**Dry-run mode**: Execution mode that runs all pre-flight checks (DAG validation, the [[Built-in check|built-in checks]] Items declare, etc.) without invoking any Step's actual logic. The result tells you whether the Flow *would* succeed if run for real — no compute, no writes.
_Avoid_: dry mode, preview mode, simulation

### Catalog Developer Vocabulary

**Binding**: Where and how a Catalog Item is stored, declared on the Item with `.Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("raw/companies.csv"))`: a [[Format]] and a [[Medium]], or a store such as `b.Using<ShopDbContext>().EFCoreTable(…)`. A binding is a description: reading it does no I/O and needs no services, so every environment's bindings can be listed and checked before anything connects. Its values can be overridden without a rebuild under `Flowthru:Catalog:<Label>:<Key>`; its type can't. An Item without `.Bind` gets an in-memory binding when it is only an intermediate, and a strict Catalog (`RequireExplicitBindings`) makes a missing `.Bind` a build error (FT1410). FUnit replaces the binding with a fixture and never touches the real one. `flowthru catalog list --env <name>` prints each Item's binding in that environment, naming the configuration key behind each overridden value and redacting secrets.
_Avoid_: backing, adapter (the live object a binding builds), profile (an earlier design that kept bindings apart from Items)

**Environment**: One case of a Catalog's closed environment type, such as `Development`, `Staging` and `Production` nested in an abstract `Deployment` record. A Catalog that varies derives from `CatalogAbstract<TEnv>` and binds the Items that differ with `.Bind((env, b) => env switch { … })`; a switch that misses a case is a build error (FT0001), so adding an environment asks every divergent Item for a decision. The run's environment comes from `--env`, then `DOTNET_ENVIRONMENT`, then `ASPNETCORE_ENVIRONMENT`, then `Development`; a name with no case fails pre-flight (FT3012). Checks never vary by environment.
_Avoid_: profile, stage (collides with [[Staging item]]), catalog subclass (the pattern environments replaced)

**Check**: A rule an Item's data should meet, declared on the Item with a "should" label that names it everywhere: `.CheckEach(condition: c => c.Id > 0, label: "ids should be positive")` judges each row, `.Check(…)` a single value or a whole dataset through ODCS-named metrics (`r => r.DuplicateValues(c => c.Id).MustBe(0)`). Severity is `Error` (the default), `Warn` or `Info`. A failure's consequence depends on its [[Check timing]]; a passing result is cached until the check's definition or the Item's data changes. [[Built-in check|Built-in checks]] are checks the binding answers.
_Avoid_: expectation, assertion, validation (Flowthru's validation is pre-flight as a whole), test (an [[Item test]] tests checks)

**Check timing**: When a [[Check]] runs: a set of `CheckAt` flags passed as `at:` (`PreFlightSample`, `PreFlightFull`, `BeforeWrite`, `AfterWrite`, `BeforeRead`, `OnDemand`, and `Promise` for both writes), or, without `at:`, `Auto`, which Flowthru derives from the Item's role in the run and its binding. `.CheckGroup(at:, group:)` gives several checks one set. A `BeforeWrite` failure fails the Step and nothing is written; an `AfterWrite` failure on data that couldn't be withheld marks the Item invalid, and readers refuse it until it is rewritten or `flowthru check` passes. `flowthru catalog checks --env <name>` prints each check's resolved timings.
_Avoid_: validation depth (`--validation-depth` picks which pre-flight timings run, not when a check runs), hook

**Observation**: A value an Item records about its data every run, judged by nothing: `.Observe(metric: r => r.Average(c => c.Rating), label: "mean rating")`. Observations never fail a run. Runs and `flowthru check` print them, they're cached beside check results, and an [[Item test]] asserts one with `report.Observed<decimal>(label: "mean rating")`.
_Avoid_: metric (the lambda an observation applies), check (an observation can't fail), observation-only (the old name of a cache-neutral service dependency, which is unrelated)

**Item test**: An FUnit test of an Item's [[Check|checks]], in a nested `[FUnitItemTests(nameof(Companies))]` class beside the Item. Each method names a fixture file by format (`[CsvFixture("companies_duplicate_ids.csv")]`, `[JsonFixture(…)]`, …), which replaces the Item's binding for that test, and declares the outcome by label: `[Fails(label: "ids should be unique")]` (together, the exact set that fails), `[Passes(…)]`, `[Skips(…)]`, or `[FailsToLoad]`. `[FUnitItemTest]` evaluates rows built in the test instead. Analyzers flag an unknown label (FU200) and a check no test fails (FU201).
_Avoid_: data test, contract test, fixture test

**Capability**: Something a Catalog Item's binding can do beyond load and save: stream its rows (`.Streamable()`), take a streamed write (`.StreamingSink()`), have a [[Staging item]] (`.Staged()`), say where its bytes live (`.ByteAddressable()`), move its rows natively in bulk (`.BulkExportable()`, `.BulkImportable()`), keep its data past the run (`.Persistent()`), or be cleared after a run that succeeds (`.Transient()`). Byte addressing and the two bulk capabilities are in-place capabilities: any of them gives the Item an [[In-place view]]. An Item has a capability only when its declaration opts in, whatever its storage could do. The Catalog Developer asks for one with an [[Opt-in]]; the compiler then checks that every environment's binding has it.
_Avoid_: feature, trait (Flowthru's `BindingTraits` are fixed facts about a binding, not capabilities)

**Built-in check**: A structural check the Item's binding answers by probing the store — `.CheckExists()` ("should exist"), `.CheckConformsToSchema()` ("should conform to the schema"), `.CheckEveryRowDeserializes()` ("every row should deserialize") and `.CheckWriteTarget()` ("write target should be reachable"). "Should exist" runs on every Item without declaring it (`.WithoutCheckExists()` opts out); the others are opt-in, declared on the Item like any check. Each takes an optional `at:` and runs only at pre-flight or on demand. A failed one marks the checks after it Skipped.
_Avoid_: inspection, InspectShallow/InspectDeep (the pre-check names)

**Data category**: A directory indicating where in the Flow lifecycle a Catalog Item sits, `_NN_<Name>` in the C# `Catalogs/` and `NN_<Name>` for its files in `data/` — `_01_Raw`, `_02_Intermediate`, `_03_Primary`, `_04_Feature`, `_05_ModelInput`, `_06_Models`, `_07_ModelOutput`, `_08_Reporting`. The Catalog is split into `Catalog.{Category}.cs` partial files per category; not every project uses all eight.
_Avoid_: data layer (collides with three-tier/onion architecture), tier, zone, lake layer
*Note*: the Core context's `DAG` entry uses "category" in the formal mathematical sense (objects + morphisms); here, "category" is the classification sense (Raw, Models, etc.). Context disambiguates.

**Configuration Item**: A Catalog Item whose [[Binding]] is a section of `IConfiguration` (typically `appsettings.json`) rather than a data file. Declared with `Declare(Item.Of<T>(...).Bind(b => b.FromConfiguration().AtSection(...)))`; Steps consume Configuration Items the same way they consume any other input — the framework re-reads the bound section and re-invalidates dependent step caches when the config file changes.
_Avoid_: config, options object, settings

**Recorded metadata**: Durable state Flowthru records about a Catalog's Items that no run can regenerate — which Items are marked invalid, with every Error check their stored data failed (an `AfterWrite` check that couldn't be withheld, or one `flowthru check` ran on an Item a Step writes), so readers refuse them until a Step rewrites them and the checks pass; and the [[Ownership record|ownership records]] of the namespaces and tables runs created. A versioned, bindable document: by default every Catalog shares `.flowthru/metadata.json`, and a Catalog Developer binds their Catalog's elsewhere with `BindRecordedMetadata`. It is always bound to a store that persists (a file, an object, a [[State table]] row), never to memory. Unlike the cache manifest, it is never discarded on a version change; `flowthru migrate` upgrades it.
_Avoid_: cache (the cache can be thrown away; recorded metadata can't), state file

**Invalid mark**: The [[Recorded metadata]] entry that makes readers refuse an Item: every Error [[Check]] its stored data failed, keyed by check, each with the check's definition and the fingerprint of the data it judged. A Step's write replaces it with that write's results, so a write that passes clears it; `flowthru check` adds the failures it finds on an Item a Step writes and never removes one. Only a rewrite clears a mark: data fixed by hand stays refused, as missing data would.
_Avoid_: invalid flag, lifting a mark

**State lock**: The lock each [[Recorded metadata]] document carries, so operations never write it over one another. A run that writes holds it shared with other runs; `flowthru check`, `flowthru migrate --apply` and `flowthru clean --apply` hold it alone, so a check never judges an Item while a Step rewrites it. Each holder has a lease it renews: one that stops renewing loses the lock when the lease expires. An operation that finds the lock held is refused (FT3030) unless it was given `--wait <timeout>`. `flowthru unlock` shows who holds it and breaks a holder's lock by id. The lock record lives beside the document (`metadata.json.lock`, or the row keyed `metadata.lock` in a [[State table]]), in any store that implements `ISupportsStateLock`.
_Avoid_: run lock (checks, migrations and cleans hold it too), mutex, lease (the lease is how long a holder keeps it)

**State table**: The table `modelBuilder.AddFlowthruState()` maps into a `DbContext`, in which Flowthru keeps its own documents ([[Recorded metadata]], the cache manifest) as rows, each bound with `b.Json().Using<TContext>().EFCoreDocument(key)`, and each document's [[State lock]] in the sibling row `<key>.lock`. Part of the context's model, so it appears in the context's migrations; a context without migrations gets it from Flowthru when an operation first takes the state lock.
_Avoid_: metadata table, Flowthru's database

**Check exit code**: What `flowthru check` exits with. A number from 0 to 125 is how many checked Items are marked invalid ([[Invalid mark]]), capped at 125. 255 means the check couldn't judge everything it was asked to. 0 means no checked Item is refused.
_Avoid_: failure count (it counts Items, not failed checks)

**Migration (recorded state)**: Upgrading recorded metadata, and any other durable document Flowthru or an extension keeps, to the version the installed Flowthru reads — one version step at a time, with `flowthru migrate` (plan) and `flowthru migrate --apply` (write). Code changes are not migrations in this sense: they go through the analyzers' code fixes.
_Avoid_: schema migration (suggests database DDL), upgrade (too broad)

**Provisioning**: What a run does before it writes an Item: it creates what the Item needs and is missing, such as a database schema and table, and the tables their foreign keys reference. It only adds: no run drops, alters or empties anything, and a `--dry-run` creates nothing. A failure fails pre-flight (FT3024).
_Avoid_: ephemeral resource, auto-migration

**Namespace**: A place in a store that holds many Items and can be created and dropped as a whole, with an identity the store guarantees: today a PostgreSQL schema, identified by its object ID. `public` and the system schemas are never Flowthru's.
_Avoid_: owned schema

**Ownership record**: The [[Recorded metadata]] entry saying a run created a table, or a [[Namespace]] (or a namespace was adopted): which one, its object ID, and the Item it was created for. The only thing that lets `flowthru clean` drop it. Owning a namespace never makes Flowthru own the tables in it.
_Avoid_: lease, ownership marker

**Clean**: `flowthru clean` lists each table and [[Namespace]] with an [[Ownership record]] that it would drop, and `clean --apply` drops them: the tables first, each only while its object ID still matches, then each namespace left empty. Nothing is dropped with what it holds, so a table no run created survives and keeps its namespace. `clean adopt <items>` records an existing namespace as Flowthru's, so a later clean may drop it once it is empty, and drops nothing.
_Avoid_: purge, teardown command

**Format**: The half of a file binding that says how the bytes are read and written: `b.Json()`, `b.Csv()`, `b.Parquet()`. A format's capabilities are about its encoding, such as streaming rows. Combined with a [[Medium]] to make a binding: `b.Csv().OnLocal(LocalRoot.Data).At("orders.csv")`.
_Avoid_: serializer, file type

**Medium**: The half of a file binding that says where the bytes live and how they're reached: a local file under a [[Root]] (`.OnLocal(LocalRoot.Data).At(path)`), or a remote store through its own method (`.OnS3(bucket).At(key)`, `.OnHttp(baseUri).At(path)`). A medium's capabilities are about the store, such as staging a write or exposing the bytes' location. `.AtPath(…)` takes an absolute local path only: a relative one is a build error (FT1421) or fails pre-flight, and a location with a scheme (`s3://`) fails pre-flight.
_Avoid_: backend, storage (too broad: a database binding is both format and medium)

**Root**: A named directory that local files sit under, the way an S3 object sits in a bucket: `LocalRoot.Data` (shipped by Flowthru) or one a Catalog declares with `LocalRoot.Named("Raw")`. An Item names its root and a path under it (`b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/companies.csv")`); the host says where the root is with `flowthru.BindRoot(LocalRoot.Data, "/srv/data")`, and configuration can move it under `Flowthru:Roots:<Name>`. A root no host binds fails pre-flight (FT3019), naming the Items on it. `flowthru catalog list` shows each local Item's root and the directory it resolved to.
_Avoid_: data root, base path, data directory

**Opt-in**: A call on an Item's declaration, before `.Bind`, that asks for a [[Capability]]: `Item.Of<IEnumerable<Order>>("Orders").Streamable().Bind(…)`. Opt-ins can come in any order. A view that needs a capability (`catalog.Orders.AsStream()`) is a build error (FT1414) when the declaration doesn't opt in.

**Constraint**: A call on an Item's declaration that limits how Flows may use it, whatever its binding: `.ReadOnly()` (no Step writes it), `.WriteOnly()` (no Step reads it), `.MaxWriters(n)` and `.MaxReaders(n)` (at most `n` Steps use its store at once). A Step that writes a read-only Item, or reads a write-only one, is a build error (FT1102, FT1415), or a pre-flight error (FT3010) where the build can't see the declaration. Unlike an [[Opt-in]], a constraint asks nothing of the binding.
_Avoid_: restriction (its earlier name), flag, mode
