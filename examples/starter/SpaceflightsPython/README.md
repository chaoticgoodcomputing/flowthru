# SpaceflightsPython Starter

> [!NOTE]
> How do I write Python Steps that join data, consume options, and produce visualizations?

This project demonstrates Python Steps with multi-input joins, configuration-bound options, and visualization outputs (PNG bytes and Plotly JSON) — extending the single-input pattern from IrisPython to the richer Step shapes Spaceflights demands.

This project:

- Mirrors vanilla Spaceflights's Flow structure — same three Flows, Steps, Schemas, and Catalog.
- Implements every Step in Python instead of C# — same `@step` decorator and `uv`-managed environment as IrisPython.
- Adds a 3-way Polars join in `create_model_input_table.py`, configuration-bound options in `split_data.py`, a confusion-matrix PNG export in `create_confusion_matrix.py`, and dual Plotly serializations in `compare_passenger_capacity.py`.
- Lands reports as PNG bytes and Plotly JSON in `data/08_Reporting/`.

Assumes you've worked through [Spaceflights](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/Spaceflights) and [IrisPython](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/IrisPython). Modeled after [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)' Spaceflights tutorial.

## Getting Started

Requires Python 3.10+ and the [`uv`](https://docs.astral.sh/uv/) CLI (install via [`uv`'s installer](https://docs.astral.sh/uv/getting-started/installation/) if you don't already have it). Bootstrap the Python environment, then run:

```bash
uv sync --project src/SpaceflightsPython
dotnet run --project src/SpaceflightsPython
```

The confusion matrix PNG lands at [`data/08_Reporting/confusion_matrix.png`](./data/08_Reporting/confusion_matrix.png); the Plotly figure JSONs land in [`data/08_Reporting/`](./data/08_Reporting/).

## Concepts

- **[Multi-input Python Step](./src/SpaceflightsPython/Flows/DataProcessing/Steps/create_model_input_table.py):** each parameter's annotation names the Schema it receives, using Python types the build generates from the C# Schemas. `create_model_input_table` joins three Catalog Items (`PreprocessedShuttles`, `PreprocessedCompanies`, `Reviews`) with Polars, and `dotnet build` checks its columns — the multi-input shape extends IrisPython's single-input pattern.
- **[Options bound from configuration](./src/SpaceflightsPython/Flows/DataScience/Steps/split_data.py):** a Python Step can receive an Options Schema whose values come from `appsettings.json` rather than from an upstream Step. `split_data` consumes [`SplitDataOptions`](./src/SpaceflightsPython/Flows/DataScience/Schemas/SplitDataOptions.cs); Python reads `TestSize`, `RandomState`, and `Features` as PascalCase dict keys, mirroring the C# property names.
- **[PNG visualization output](./src/SpaceflightsPython/Flows/Reporting/Steps/create_confusion_matrix.py):** Python Steps can return raw `bytes` for image outputs. `create_confusion_matrix` renders a matplotlib heatmap to PNG bytes; Flowthru persists the result through a file-backed Catalog Item.
- **[Plotly JSON serialization](./src/SpaceflightsPython/Flows/Reporting/Steps/compare_passenger_capacity.py):** the same file declares two sibling `@step` functions to demonstrate both Plotly authoring styles — `plotly.express` and `plotly.graph_objects` — each serializing to JSON via `pio.to_json()` for downstream rendering in JS dashboards or notebooks.

## Structure

### Diagram

<!-- flowthru:mermaid:start -->
```mermaid
flowchart TB

    %% External Data Inputs
    Companies[("Companies")]
    Reviews[("Reviews")]
    Shuttles[("Shuttles")]
    SplitDataOptions{{"SplitDataOptions"}}

    subgraph DataProcessing["DataProcessing"]
        PreprocessCompanies["PreprocessCompanies<br>──<br>IPythonExecutor"]
        PreprocessedCompanies[("PreprocessedCompanies")]
        PreprocessShuttles["PreprocessShuttles<br>──<br>IPythonExecutor"]
        PreprocessedShuttles[("PreprocessedShuttles")]
        CreateModelInputTable["CreateModelInputTable<br>──<br>IPythonExecutor"]
        ModelInputTable[("ModelInputTable")]
    end

    subgraph DataScience["DataScience"]
        SplitData["SplitData<br>──<br>IPythonExecutor"]
        XTrain[("XTrain")]
        XTest[("XTest")]
        YTrain[("YTrain")]
        YTest[("YTest")]
        TrainModel["TrainModel<br>──<br>IPythonExecutor"]
        Regressor[("Regressor")]
        EvaluateModel["EvaluateModel<br>──<br>IPythonExecutor"]
        ModelMetrics[("ModelMetrics")]
        GeneratePredictions["GeneratePredictions<br>──<br>IPythonExecutor"]
        ModelPredictions[("ModelPredictions")]
    end

    subgraph Reporting["Reporting"]
        ComparePassengerCapacityExpress["ComparePassengerCapacityExpress<br>──<br>IPythonExecutor"]
        CapacityPlotExpress[("CapacityPlotExpress")]
        ComparePassengerCapacityGraphObj["ComparePassengerCapacityGraphObj<br>──<br>IPythonExecutor"]
        CapacityPlotGraphObj[("CapacityPlotGraphObj")]
        CreateConfusionMatrix["CreateConfusionMatrix<br>──<br>IPythonExecutor"]
        ConfusionMatrix[("ConfusionMatrix")]
    end

    %% Service legend
    subgraph service_legend["services"]
        svc_Flowthru_Step_Python_IPythonExecutor["IPythonExecutor<br>• cache: neutral<br>• cap: 1"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_Flowthru_Step_Python_IPythonExecutor serviceNode

    %% Edges
    Companies --> PreprocessCompanies
    PreprocessCompanies --> PreprocessedCompanies
    Shuttles --> PreprocessShuttles
    PreprocessShuttles --> PreprocessedShuttles
    PreprocessedShuttles --> CreateModelInputTable
    PreprocessedCompanies --> CreateModelInputTable
    Reviews --> CreateModelInputTable
    CreateModelInputTable --> ModelInputTable
    PreprocessedShuttles --> ComparePassengerCapacityExpress
    ComparePassengerCapacityExpress --> CapacityPlotExpress
    PreprocessedShuttles --> ComparePassengerCapacityGraphObj
    ComparePassengerCapacityGraphObj --> CapacityPlotGraphObj
    ModelInputTable --> SplitData
    SplitDataOptions --> SplitData
    SplitData --> XTrain
    SplitData --> XTest
    SplitData --> YTrain
    SplitData --> YTest
    XTrain --> TrainModel
    YTrain --> TrainModel
    TrainModel --> Regressor
    Regressor --> EvaluateModel
    XTest --> EvaluateModel
    YTest --> EvaluateModel
    EvaluateModel --> ModelMetrics
    Regressor --> GeneratePredictions
    XTest --> GeneratePredictions
    YTest --> GeneratePredictions
    GeneratePredictions --> ModelPredictions
    ModelPredictions --> CreateConfusionMatrix
    CreateConfusionMatrix --> ConfusionMatrix

```
<!-- flowthru:mermaid:end -->

### Files

<!-- flowthru:filetree:start -->
```
SpaceflightsPython/
├── data/
│   ├── 01_Raw/
│   │   ├── companies.csv
│   │   ├── NOTICE
│   │   ├── reviews.csv
│   │   └── shuttles.xlsx
│   ├── ...
│   └── 08_Reporting/
│       ├── confusion_matrix.png
│       ├── shuttle_passenger_capacity_plot_exp.json
│       └── shuttle_passenger_capacity_plot_go.json
└── src/
    └── SpaceflightsPython/
        ├── Program.cs  # entry point
        ├── Catalogs/
        │   ├── _01_Raw/
        │   │   └── Schemas/
        │   │       ├── CompanySchema.cs
        │   │       ├── ReviewSchema.cs
        │   │       └── ShuttleSchema.cs
        │   ├── ...
        │   └── _08_Reporting/
        └── Flows/
            ├── DataProcessing/
            │   └── Steps/
            │       ├── __init__.py
            │       ├── create_model_input_table.py
            │       ├── preprocess_companies.py
            │       └── preprocess_shuttles.py
            ├── DataScience/
            │   ├── Schemas/
            │   │   └── SplitDataOptions.cs
            │   └── Steps/
            │       ├── __init__.py
            │       ├── evaluate_model.py
            │       ├── generate_predictions.py
            │       ├── split_data.py
            │       └── train_model.py
            └── Reporting/
                └── Steps/
                    ├── __init__.py
                    ├── compare_passenger_capacity.py
                    └── create_confusion_matrix.py
```
<!-- flowthru:filetree:end -->
