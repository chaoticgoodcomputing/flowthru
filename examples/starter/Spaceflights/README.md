# Spaceflights Starter

> [!NOTE]
> How do I assemble a multi-Flow ETL → ML → Reporting project in Flowthru?

This project demonstrates assembling a multi-Flow ETL → ML → Reporting project on top of Flowthru's vanilla primitives.

This project:

- Ingests raw CSV and Excel shuttle data via `DataProcessing`.
- Trains a regression model on the joined output via `DataScience`.
- Emits a JSON capacity report and chart Items via `Reporting`.
- Exercises all eight `data/NN_<Name>/` categories.

Modeled after [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)' Spaceflights tutorial.

## Getting Started

```bash
dotnet run --project src/Spaceflights
```

The capacity report lands at [`data/08_Reporting/shuttle_capacity_report.json`](./data/08_Reporting/shuttle_capacity_report.json).

## Concepts

- **[Step](./src/Spaceflights/Flows/DataProcessing/Steps/PreprocessCompaniesStep.cs):** a single logical unit of work, declared as a `[FlowthruStep]`-annotated factory. Spaceflights has nine Steps across the three Flows.
- **[Schema](./src/Spaceflights/Catalogs/_01_Raw/Schemas/CompanySchema.cs):** the typed shape of data, declared once and reused by both the producing Step and the Catalog Item that holds it. The Raw schemas are the simplest in this project.
- **[Catalog](./src/Spaceflights/Catalogs/Catalog.cs):** the typed registry of Items shared across all three Flows, split into eight `Catalog.<Category>.cs` partials matching the Data categories.
- **[Catalog Item](./src/Spaceflights/Catalogs/_01_Raw/Catalog.Raw.cs):** a named handle binding a value to its backing. The Raw partial declares file-backed CSV inputs (`Companies`, `Reviews`) and an Excel sheet (`Shuttles`).
- **[Data category](./data/):** the `NN_<Name>/` directories indicating where each Item sits in the Flow lifecycle — [`01_Raw`](./data/01_Raw) through [`08_Reporting`](./data/08_Reporting). The C# for each is in the matching `src/Spaceflights/Catalogs/_NN_<Name>/`, where the `_` makes it a valid namespace.
- **[FlowBuilder](./src/Spaceflights/Flows/DataProcessing/DataProcessingFlow.cs):** assembles Steps into a Flow via `FlowBuilder.CreateFlow(...).AddStep<...>(...)`. The DataProcessing registration is the simplest of the three in this project.

## Structure

### Diagram

<!-- flowthru:mermaid:start -->
```mermaid
flowchart TB

    %% External Data Inputs
    Companies[("Companies")]
    ConfusionMatrixOptions{{"ConfusionMatrixOptions"}}
    ModelOptions{{"ModelOptions"}}
    Reviews[("Reviews")]
    Shuttles[("Shuttles")]

    subgraph DataProcessing["DataProcessing"]
        PreprocessCompanies["PreprocessCompanies"]
        PreprocessedCompanies[("PreprocessedCompanies")]
        PreprocessShuttles["PreprocessShuttles"]
        PreprocessedShuttles[("PreprocessedShuttles")]
        CreateModelInputTable["CreateModelInputTable"]
        ModelInputTable[("ModelInputTable")]
    end

    subgraph DataScience["DataScience"]
        SplitData["SplitData"]
        XTrain[("XTrain")]
        XTest[("XTest")]
        TrainModel["TrainModel"]
        Regressor[("Regressor")]
        EvaluateModel["EvaluateModel"]
        ModelMetrics[("ModelMetrics")]
        ModelPredictions[("ModelPredictions")]
    end

    subgraph Reporting["Reporting"]
        ComparePassengerCapacity["ComparePassengerCapacity"]
        ShuttleCapacityReport[("ShuttleCapacityReport")]
        GeneratePassengerCapacityChart["GeneratePassengerCapacityChart"]
        ShuttlePassengerCapacityChart[("ShuttlePassengerCapacityChart")]
        GenerateConfusionMatrixChart["GenerateConfusionMatrixChart"]
        ConfusionMatrixChart[("ConfusionMatrixChart")]
    end

    %% Edges
    Companies --> PreprocessCompanies
    PreprocessCompanies --> PreprocessedCompanies
    Shuttles --> PreprocessShuttles
    PreprocessShuttles --> PreprocessedShuttles
    PreprocessedShuttles --> CreateModelInputTable
    PreprocessedCompanies --> CreateModelInputTable
    Reviews --> CreateModelInputTable
    CreateModelInputTable --> ModelInputTable
    PreprocessedShuttles --> ComparePassengerCapacity
    ComparePassengerCapacity --> ShuttleCapacityReport
    PreprocessedShuttles --> GeneratePassengerCapacityChart
    GeneratePassengerCapacityChart --> ShuttlePassengerCapacityChart
    ModelInputTable --> SplitData
    ModelOptions --> SplitData
    SplitData --> XTrain
    SplitData --> XTest
    XTrain --> TrainModel
    TrainModel --> Regressor
    Regressor --> EvaluateModel
    XTest --> EvaluateModel
    EvaluateModel --> ModelMetrics
    EvaluateModel --> ModelPredictions
    ModelPredictions --> GenerateConfusionMatrixChart
    ConfusionMatrixOptions --> GenerateConfusionMatrixChart
    GenerateConfusionMatrixChart --> ConfusionMatrixChart

```
<!-- flowthru:mermaid:end -->

### Files

<!-- flowthru:filetree:start -->
```
Spaceflights/
├── data/
│   ├── 01_Raw/
│   │   ├── companies.csv
│   │   ├── NOTICE
│   │   ├── reviews.csv
│   │   └── shuttles.xlsx
│   ├── ...
│   └── 08_Reporting/
│       └── shuttle_capacity_report.json
└── src/
    └── Spaceflights/
        ├── Program.cs  # entry point
        ├── Catalogs/
        │   ├── _01_Raw/
        │   │   └── Schemas/
        │   │       ├── CompanySchema.cs
        │   │       ├── ReviewSchema.cs
        │   │       └── ShuttleSchema.cs
        │   ├── ...
        │   └── _08_Reporting/
        │       └── Schemas/
        │           └── ShuttleCapacityReport.cs
        └── Flows/
            ├── DataProcessing/
            │   └── Steps/
            │       ├── CreateModelInputTableStep.cs
            │       ├── PreprocessCompaniesStep.cs
            │       └── PreprocessShuttlesStep.cs
            ├── DataScience/
            │   └── Steps/
            │       ├── EvaluateModelStep.cs
            │       ├── SplitDataStep.cs
            │       └── TrainModelStep.cs
            └── Reporting/
                └── Steps/
                    ├── ComparePassengerCapacityStep.cs
                    ├── CreateConfusionMatrixStep.cs
                    └── GeneratePassengerCapacityChartStep.cs
```
<!-- flowthru:filetree:end -->
