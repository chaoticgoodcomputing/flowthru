# Iris Starter

> [!NOTE]
> How do I train and evaluate a model end-to-end in Flowthru?

This project demonstrates training and evaluating a multi-class classifier end-to-end in Flowthru.

This project:

- Splits and one-hot-encodes the raw iris dataset via `DataEngineering`.
- Trains a multi-class classifier, predicts on the test set, and evaluates accuracy via `DataScience`.
- Emits the final accuracy metrics as a small JSON report.

Modeled after [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)' Iris starter.

## Getting Started

```bash
dotnet run --project src/Iris
```

The metrics file lands at [`data/08_Reporting/metrics.json`](./data/08_Reporting/metrics.json).

## Concepts

- **[Step](./src/Iris/Flows/DataEngineering/Steps/SplitAndEncodeStep.cs):** a single logical unit of work, declared as a `[FlowthruStep]`-annotated factory. Iris has four Steps total across the two Flows.
- **[Schema](./src/Iris/Catalogs/_01_Raw/Schemas/IrisRawSchema.cs):** the typed shape of data, declared once and reused by the producing Step and the Catalog Item that holds it. `IrisRawSchema` declares the five iris features as required properties, with `[SerializedLabel]` mapping to the JSON field names.
- **[Catalog](./src/Iris/Catalogs/Catalog.cs):** the typed registry of Items shared across both Flows, split into `Catalog.<Category>.cs` partials matching the Data categories.
- **[Catalog Item](./src/Iris/Catalogs/_01_Raw/Catalog.Raw.cs):** a named handle binding a value to its backing. The Raw partial declares `IrisRaw`, JSON-backed at `flowers.json`, with checks stating what its data should look like. A Step that reads `IrisRaw` doesn't run if one fails.
- **[Data category](./data/):** the `NN_<Name>/` directories indicating where each Item sits in the Flow lifecycle — [`01_Raw`](./data/01_Raw) through [`08_Reporting`](./data/08_Reporting). The C# for each is in the matching `src/Iris/Catalogs/_NN_<Name>/`, where the `_` makes it a valid namespace.
- **[FlowBuilder](./src/Iris/Flows/DataEngineering/DataEngineeringFlow.cs):** assembles Steps into a Flow via `FlowBuilder.CreateFlow(...).AddStep<...>(...)`. The single-Step DataEngineering Flow is the simpler of the two registrations in this project.

## Structure

### Diagram

<!-- flowthru:mermaid:start -->
```mermaid
flowchart TB

    %% External Data Inputs
    IrisRaw[("IrisRaw")]
    SplitOptions{{"SplitOptions"}}
    TrainModelOptions{{"TrainModelOptions"}}

    subgraph DataEngineering["DataEngineering"]
        SplitAndEncode["SplitAndEncode"]
        IrisFeatures[("IrisFeatures")]
        TrainX[("TrainX")]
        TrainY[("TrainY")]
        TestX[("TestX")]
        TestY[("TestY")]
    end

    subgraph DataScience["DataScience"]
        TrainModel["TrainModel"]
        IrisModel[("IrisModel")]
        Predict["Predict"]
        Predictions[("Predictions")]
        Evaluate["Evaluate"]
        Metrics[("Metrics")]
    end

    %% Edges
    IrisRaw --> SplitAndEncode
    SplitOptions --> SplitAndEncode
    SplitAndEncode --> IrisFeatures
    SplitAndEncode --> TrainX
    SplitAndEncode --> TrainY
    SplitAndEncode --> TestX
    SplitAndEncode --> TestY
    TrainX --> TrainModel
    TrainY --> TrainModel
    TrainModelOptions --> TrainModel
    TrainModel --> IrisModel
    IrisModel --> Predict
    TestX --> Predict
    Predict --> Predictions
    Predictions --> Evaluate
    TestY --> Evaluate
    Evaluate --> Metrics

```
<!-- flowthru:mermaid:end -->

### Files

<!-- flowthru:filetree:start -->
```
Iris/
├── data/
│   ├── 01_Raw/
│   │   └── flowers.json
│   ├── ...
│   └── 08_Reporting/
│       └── metrics.json
└── src/
    └── Iris/
        ├── Program.cs  # entry point
        ├── Catalogs/
        │   ├── _01_Raw/
        │   │   └── Schemas/
        │   │       └── IrisRawSchema.cs
        │   ├── ...
        │   └── _08_Reporting/
        │       └── Schemas/
        │           └── MetricsSchema.cs
        └── Flows/
            ├── DataEngineering/
            │   └── Steps/
            │       └── SplitAndEncodeStep.cs
            └── DataScience/
                └── Steps/
                    ├── EvaluateModelStep.cs
                    ├── PredictStep.cs
                    └── TrainModelStep.cs
```
<!-- flowthru:filetree:end -->
