# Flowthru.Extensions.Python

Run Python functions as Steps inside a Flowthru Flow. A `@step`-decorated function in a `.py`
module becomes a first-class Step in the DAG — wired between typed Catalog Items, validated at
pre-flight, and cached like any C# Step. Rows cross the C#/Python boundary as Apache Arrow, so
a Step that hands `IEnumerable<TSchema>` to Python receives a `pandas.DataFrame` and returns
one, with no glue code in between.

[![coverage](https://codecov.io/gh/chaoticgoodcomputing/flowthru/branch/main/graph/badge.svg?component=flowthru_extensions_python)](https://codecov.io/gh/chaoticgoodcomputing/flowthru)

## Mental model

A Flowthru Step is a typed transform from input Items to output Items. This package lets that
transform live in Python instead of C# — the Flow doesn't care which side a Step runs on. Bring
your data-science mental model: a function that takes one or more DataFrames and returns one,
decorated so Flowthru knows its input and output schemas. The engine owns scheduling, type
contracts, and caching; you own the `pandas`/`scikit-learn`/`numpy` body. Python Steps run
through a single subprocess worker, so the scheduler serializes them — fan-out parallelism is a
C#-side property, not a Python one.

## Install

```bash
dotnet add package Flowthru.Extensions.Python
```

Register Python support, then add a Python Step that points at a module and function:

```csharp
services.AddFlowthru(flowthru =>
{
    flowthru.RegisterCatalog(sp => new Catalog(basePath, sp.GetRequiredService<IConfiguration>()));
    flowthru.UsePython(python =>
    {
        python.ModuleSearchPaths.Add(basePath);
        python.VenvPath = venvPath;
    });

    flowthru
        .RegisterFlow<Catalog, IPythonExecutor>("DataProcessing", DataProcessingFlow.Create)
        .WithDescription("Preprocesses companies and shuttles using Python");
});
```

```csharp
public static BuiltFlow Create(Catalog catalog, IPythonExecutor executor) =>
    FlowBuilder.CreateFlow("DataProcessing", pipeline =>
    {
        pipeline.AddPythonStep(
            label: "PreprocessCompanies",
            module: "Flows.DataProcessing.Steps.preprocess_companies",
            function: "preprocess_companies",
            input: catalog.Companies,
            output: catalog.PreprocessedCompanies,
            executor: executor
        );
    });
```

The Python side declares its schemas on the decorator:

```python
import pandas as pd
from flowthru import step

@step(inputs=["CompanySchema"], outputs=["PreprocessedCompanySchema"], cacheable=True)
def preprocess_companies(companies: pd.DataFrame) -> pd.DataFrame:
    companies["iata_approved"] = companies["iata_approved"] == "t"
    return companies
```

A step whose output is a single record returns a `dict`. Its keys are the schema's `[SerializedLabel]`
labels or its C# property names:

```python
@step(inputs=["PredictionSchema", "TargetLabelSchema"], outputs="AccuracyReportSchema")
def report_accuracy(predictions: pd.DataFrame, test_y: pd.DataFrame) -> dict:
    ...
    return {"accuracy": accuracy, "total_samples": total}
```

A key that matches neither fails the step, and so does leaving out a `required` property. A property
that isn't `required` keeps its default when its key is missing. A record passed *into* a step is a
`dict` keyed by property name: `options["TestSize"]`.

## Type-check Steps against your C# Schemas

With checking on, `dotnet build` turns every `[FlowthruSchema]` into a Python type and runs
[Pyrefly](https://pyrefly.org) over your Steps. A misspelled column, a forgotten output column, or
a column renamed only in C# becomes a build error at its line in the `.py` file.

1. Add the packages: `uv add polars` and `uv add --dev pyrefly==1.5.3`, then `uv sync`.
2. Add a `pyrefly.toml` beside your `.csproj`:

   ```toml
   preset = "default"
   project-includes = ["Flows"]
   search-path = ["_generated", "."]
   ```

3. Set `<FlowthruPythonTypeCheck>error</FlowthruPythonTypeCheck>` in the `.csproj` (`off` by
   default; `warn` reports without failing the build), and git-ignore `_generated/`.
4. Annotate the Step with the generated types:

   ```python
   import polars as pl
   from flowthru import step
   from flowthru_schemas import frames, records

   @step()
   def rate(companies: frames.CompanySchema, options: records.FilterOptions) -> frames.RatedCompanySchema:
       return companies.filter(pl.col("rating") >= options["MinimumRating"]).select("id", "rating")
   ```

On CI, run `uv sync` before `dotnet build`. Pyrefly runs from the project's `.venv`, and without one
the build can't check your Steps. That's a warning on your machine, so a fresh clone still builds. In
`error` mode it fails a CI build (`CI` or `ContinuousIntegrationBuild` is `true`).

`frames.X` is a Polars DataFrame, and annotating a parameter with it (or with `pl.DataFrame` or
`pl.LazyFrame`) is what makes Flowthru pass Polars. Unannotated and `pd.DataFrame` parameters
still receive pandas, whose columns no type checker verifies. `records.X` is the `dict` a
singleton Item arrives as.

The annotations also name the Step's Schemas, so `@step` doesn't have to. Several outputs are
written `tuple[frames.A, frames.B]`, and a parameter with a default isn't counted as an input.
`inputs=` and `outputs=` still work, and are how a pandas Step names its Schemas. A Step that
names a different Schema in each place fails the build (`FTPY2011`), as does one that names none
(`FTPY2012`).

Pyrefly's DataFrame support is experimental, so pin its version. As of 1.5.3:

- `join` keeps its columns only with `on=`; with `left_on`/`right_on` or `maintain_order`, rename
  the key or sort afterwards instead. A table it loses track of fails at the typed return, so
  this shows up as an error, never as a silent pass.
- A misspelled column inside `filter(pl.col(...))` isn't caught until the Step runs.
- Text functions and `replace` hide a column's type, and the whole table's unless the result is
  named: write `with_columns(price=pl.col("price").str.replace(...))`, then `cast` it in a second
  call.
- A `decimal` or list column stops it checking every column of that table. The build says which
  Schemas this affects.

## Python environment

Declare packages in `pyproject.toml`, lock them with `uv lock`, and copy `pyproject.toml`,
`uv.lock` and `.python-version` to the output directory. Each run starts with
`uv sync --frozen --no-dev` there, which takes milliseconds when nothing changed:

- The environment always has exactly what `uv.lock` names. A package installed by hand is
  removed, and development dependencies are left out.
- If `uv` is missing or the sync fails, the run stops at pre-flight and says why.
- To manage the environment yourself, set `VenvPath` to it. Flowthru then uses it as it is.

To deploy without Python or `uv`, set `FlowthruBundlePython` to `true` in the project.
`dotnet publish` then puts a standalone Python with the locked packages beside the app. See
[Deploying a Flow in a Container](https://github.com/chaoticgoodcomputing/flowthru/blob/main/docs/guides/advanced/container-deployment.md#python-steps).
