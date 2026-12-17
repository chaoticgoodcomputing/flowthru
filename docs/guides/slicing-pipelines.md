---
title: Slicing Flows
description: Execute subsets of a flow with --from, --to, --only, --exclude and --flow — useful for testing specific steps, debugging data flow, or running portions of a large flow.
---

Execute subsets of your flow using slicing strategies. This is useful for testing specific steps, debugging data flow, or running specific portions of large flows.

## Label Resolution

A Flowthru flow is a **bipartite graph** of steps and catalog items. Every edge is an input or output relationship between a step and an item. All slicing flags accept either kind of label:

- **Step label** — resolved directly to that step.
- **Catalog item label** — resolved to the step(s) that produce or consume that item.

This means `--from PreprocessShuttles` and `--from raw_shuttles` are equivalent when `PreprocessShuttles` is the only consumer of `raw_shuttles`. You do not need to know which kind of label you are providing — Flowthru resolves uniformly, step-first, item fallback.

## CLI Usage

Flowthru supports four slicing flags (`--from`, `--to`, `--only`, `--exclude`), which compose via intersection, and `--flow`, which runs one registered flow on its own.

### Flow Selection

**Run a specific flow from a multi-flow project:**
```bash
dotnet run --project src/Spaceflights --flow DataScience
```

Flowthru always merges all registered flows into a unified DAG before execution. `--flow` runs what the named flow's declared outputs need, across flow boundaries. Without it, all flows execute. `--flow` can't be combined with the slicing flags; to filter by flow alongside them, exclude the flows you don't want with `--exclude flows:<Label>` (below).

### From

**Run from a label and everything downstream:**
```bash
dotnet run --project src/Spaceflights --from PreprocessCompanies
dotnet run --project src/Spaceflights --from raw_companies
```

If the label matches a step, that step and all its downstream dependents are included. If it matches a catalog item, all steps that consume that item (and their downstream dependents) are included.

**Multiple labels:**
```bash
dotnet run --project src/Spaceflights --from PreprocessCompanies,PreprocessShuttles
```

### To

**Run everything required to produce a label:**
```bash
dotnet run --project src/Spaceflights --to CreateModelInput
dotnet run --project src/Spaceflights --to model_input
```

If the label matches a step, that step and all its upstream dependencies are included. If it matches a catalog item, the step that produces it (and all its upstream dependencies) are included.

### Only

**Run explicitly named labels plus their minimal upstream dependencies:**
```bash
dotnet run --project src/Spaceflights --only FeatureEngineering
dotnet run --project src/Spaceflights --only model_input
```

`--only` is an explicit allowlist. Upstream dependencies are automatically included to keep the sub-DAG executable, but nothing downstream is added.

### Exclude

**Drop matching steps from the rest of the slice:**
```bash
dotnet run --project src/Spaceflights --exclude ExportReport
dotnet run --project src/Spaceflights --to model_input --exclude flows:Ingest
```

A bare label drops the steps it names (a step, or the steps that read or write an item). The `flows:` prefix drops every step a flow declared. Without another slicing flag, `--exclude` drops from the whole merged DAG. Excluding a step whose output a kept step reads leaves that output as an external input: the kept step reads what is already stored, and pre-flight checks it is there.

### Combining Flags

Multiple flags narrow the result set via intersection:

```bash
dotnet run --project src/Spaceflights --from raw_companies --to model_input
```

This runs the steps downstream of `raw_companies` that are required to produce `model_input`.

**Common patterns:**

```bash
# Run a single flow
dotnet run --project src/Spaceflights --flow DataScience

# Run a segment between two points
dotnet run --project src/Spaceflights --from ValidateRawData --to CreateModelInput

# Explicit allowlist with automatic dependency resolution
dotnet run --project src/Spaceflights --only TrainModel,EvaluateModel

# Find the producer of a catalog item across all flows
dotnet run --project src/Spaceflights --to final_report

# Run up to a catalog item output, leaving one flow out
dotnet run --project src/Spaceflights --to ShuttleCapacityChart --exclude flows:DataScience
```

### Comma-Separated Values

The slicing flags accept comma-separated lists, and may be repeated (a repeated flag is a union). Labels may use glob wildcards (`*`, `?`):

```bash
dotnet run --project src/Spaceflights --only TrainModel,EvaluateModel --exclude flows:Ingest,flows:Reporting
dotnet run --project src/Spaceflights --only 'Preprocess*'
```

## Programmatic Usage

Pass a `FlowSliceStrategy` to `IFlowthruService.RunAsync`. Strategies are a small algebra: the primitives `From`, `To`, `Only` and `Flows`, combined with `And` (intersection), `Or` (union) and `Not`:

```csharp
using Flowthru.Flow;

var strategy = FlowSliceStrategy.Difference(
    new FlowSliceStrategy.And(
        FlowSliceStrategy.FromLabels("PreprocessCompanies", "PreprocessShuttles"),
        FlowSliceStrategy.ToLabels("CreateModelInput")),
    FlowSliceStrategy.InFlows("Reporting"));

var result = await service.RunAsync(strategy, cancellationToken: cancellationToken);
```

`FlowSliceStrategy.Difference(a, b)` is `And(a, Not(b))`, what `--exclude` builds. Run without a strategy (`service.RunAsync(flowLabel: null)`) to execute every flow.

## How Slicing Works

Slicing guarantees runnability — the result is always a valid sub-DAG:

1. **Flows** keeps the steps the named flows declared.
2. **Only** resolves each label to a step (or its producing step), then expands upstream to include all transitive dependencies.
3. **From** resolves each label to a step (or all steps consuming that catalog item), then expands downstream.
4. **To** resolves each label to a step (or its producing step), then expands upstream.
5. **Exclude** removes the matching steps from the rest (`Not`).
6. Multiple flags intersect — each narrows the result set.

A step left out whose output a kept step reads doesn't make the slice unrunnable: that output becomes an external input, which pre-flight checks is already stored.

## Cross-Flow Queries

The unified execution model enables cross-flow data lineage queries:

```bash
# Find which flow produces a catalog item
dotnet run --project src/Spaceflights --to intermediate_report

# Find all consumers of a shared data asset
dotnet run --project src/Spaceflights --from validated_companies
```

These queries search the merged DAG of all flows, making cross-flow dependencies transparent.

## Errors

A pattern that matches nothing fails pre-flight (FT3016) before any step runs, at every validation depth, `--dry-run` included, rather than running fewer steps than asked:

```
✗ Only pattern 'TrainModle' matches no step or item label. Did you mean 'TrainModel'?
```

```
✗ Exclude pattern 'ExportRepot' matches no step or item label. Did you mean 'ExportReport'?
```

```
✗ Flows pattern 'Reportng' matches no step's flow. Did you mean 'Reporting'? Flows: DataScience, Reporting.
```

A glob matches when any label matches it. An unknown `--flow` is a usage error (exit 2) that lists the registered flows. See [FT3016](/docs/diagnostics/FT3016.md).
