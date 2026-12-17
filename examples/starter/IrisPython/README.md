# IrisPython Starter

> [!NOTE]
> How do I write my Flowthru Steps in Python?

This project demonstrates implementing all of an Iris Flow's Steps as Python functions, with C#-declared Catalog Items and Schemas providing the typed interface.

This project:

- Mirrors vanilla Iris's Flow structure — same `DataEngineering` and `DataScience` Flows, same Schemas, same Catalog.
- Implements every Step in Python instead of C# — each is a `@step`-decorated function in a `.py` file.
- Manages the Python environment via [`uv`](https://docs.astral.sh/uv/) (declared in `pyproject.toml`, locked in `uv.lock`).
- Marshals DataFrames between C# and Python via Apache Arrow IPC — transparent to user code.

Assumes you've worked through [Iris](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/Iris), which models [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)' Iris starter.

## Getting Started

Requires Python 3.10+ and the [`uv`](https://docs.astral.sh/uv/) CLI (install via [`uv`'s installer](https://docs.astral.sh/uv/getting-started/installation/) if you don't already have it). Bootstrap the Python environment, then run:

```bash
uv sync --project src/IrisPython
dotnet run --project src/IrisPython
```

The accuracy report lands at [`data/08_Reporting/accuracy_report.json`](./data/08_Reporting/accuracy_report.json).

## Concepts

- **[`@step` decorator](./src/IrisPython/Flows/DataEngineering/Steps/split_data.py):** declares a Python function as a Flowthru Step. The decorator's `inputs=[...]` and `outputs=[...]` arguments bind the function to Schema names declared in C#.
- **[DataFrame I/O](./src/IrisPython/Flows/DataScience/Steps/train_model.py):** Python Steps consume and produce `pandas.DataFrame`s; the framework marshals them to and from C# Catalog Items via Apache Arrow IPC.
- **[Schema-name binding](./src/IrisPython/Flows/DataScience/Steps/predict.py):** the C#-Python contract is by Schema *name*, validated at Step invocation. A name typo or shape mismatch surfaces as a runtime error — Flowthru's design-time safety doesn't reach across the language boundary.
- **[`UsePython` configuration](./src/IrisPython/Program.cs):** points the Flowthru harness at the Python virtual environment and module search paths. Flowthru spawns the interpreter on demand via `IPythonExecutor`.
- **[`pyproject.toml`](./src/IrisPython/pyproject.toml):** declares the Python dependency set (`pandas`, `pyarrow`, `numpy`) and the minimum Python version. `uv sync` materializes the venv from `uv.lock`.
- **[Options binding](./src/IrisPython/Flows/DataEngineering/Schemas/SplitDataOptions.cs):** a C# `SplitDataOptions` Schema declares the Python Step's hyperparameters. The Catalog Item flows in as a typed input alongside the DataFrame.

## Structure

### Diagram

<!-- flowthru:mermaid:start -->
```mermaid
flowchart TB

    %% External Data Inputs
    IrisRaw[("IrisRaw")]
    SplitDataOptions{{"SplitDataOptions"}}

    subgraph DataEngineering["DataEngineering"]
        SplitData["SplitData<br>──<br>IPythonExecutor"]
        TrainX[("TrainX")]
        TrainY[("TrainY")]
        TestX[("TestX")]
        TestY[("TestY")]
    end

    subgraph DataScience["DataScience"]
        TrainModel["TrainModel<br>──<br>IPythonExecutor"]
        ModelWeights[("ModelWeights")]
        Predict["Predict<br>──<br>IPythonExecutor"]
        Predictions[("Predictions")]
        ReportAccuracy["ReportAccuracy<br>──<br>IPythonExecutor"]
        AccuracyReport[("AccuracyReport")]
    end

    %% Service legend
    subgraph service_legend["services"]
        svc_Flowthru_Step_Python_IPythonExecutor["IPythonExecutor<br>• cache: neutral<br>• cap: 1"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_Flowthru_Step_Python_IPythonExecutor serviceNode

    %% Edges
    IrisRaw --> SplitData
    SplitDataOptions --> SplitData
    SplitData --> TrainX
    SplitData --> TrainY
    SplitData --> TestX
    SplitData --> TestY
    TrainX --> TrainModel
    TrainY --> TrainModel
    TrainModel --> ModelWeights
    ModelWeights --> Predict
    TestX --> Predict
    Predict --> Predictions
    Predictions --> ReportAccuracy
    TestY --> ReportAccuracy
    ReportAccuracy --> AccuracyReport

```
<!-- flowthru:mermaid:end -->

### Files

<!-- flowthru:filetree:start -->
```
IrisPython/
├── data/
│   ├── 01_Raw/
│   │   └── iris.csv
│   ├── ...
│   └── 08_Reporting/
│       └── accuracy_report.json
└── src/
    └── IrisPython/
        ├── Program.cs  # entry point
        ├── Catalogs/
        │   ├── _01_Raw/
        │   │   └── Schemas/
        │   │       └── IrisRawSchema.cs
        │   ├── ...
        │   └── _08_Reporting/
        │       └── Schemas/
        │           └── AccuracyReportSchema.cs
        └── Flows/
            ├── DataEngineering/
            │   ├── Schemas/
            │   │   └── SplitDataOptions.cs
            │   └── Steps/
            │       ├── __init__.py
            │       └── split_data.py
            └── DataScience/
                └── Steps/
                    ├── __init__.py
                    ├── predict.py
                    ├── report_accuracy.py
                    └── train_model.py
```
<!-- flowthru:filetree:end -->
