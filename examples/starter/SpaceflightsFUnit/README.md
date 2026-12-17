# SpaceflightsFUnit Starter

> [!NOTE]
> How do I unit-test multi-input Steps and the checks on Catalog Items with FUnit?

This project demonstrates testing Steps that take joined and options-bound inputs, and testing the checks declared on Catalog Items against fixture files, with `Flowthru.FUnit`.

This project:

- Runs the same three Flows as vanilla Spaceflights, with checks, check timings, observations and `.Constrain` declared on its Catalog Items.
- Tests each Step next to its definition, following IrisFUnit's `Tests : FUnitContext` co-location pattern, including a 3-way join and a configuration-bound option.
- Tests the Catalog Items' checks against CSV and JSON fixture files and in-memory rows, naming each check's expected outcome by its label.
- Runs via `dotnet test`.

Assumes you've worked through [Spaceflights](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/Spaceflights) and [IrisFUnit](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/IrisFUnit). Modeled after [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)' Spaceflights tutorial.

## Getting Started

```bash
dotnet run --project src/SpaceflightsFUnit   # run the Flows
dotnet test                                  # run the Step tests and the item tests
```

The capacity report lands at [`data/08_Reporting/shuttle_capacity_report.json`](./data/08_Reporting/shuttle_capacity_report.json). Step tests and item tests are discovered from the compiled Debug assembly — no separate test project.

## Concepts

- **[Multi-input Step testing](./src/SpaceflightsFUnit/Flows/DataProcessing/Steps/CreateModelInputTableStep.cs):** Steps that take N inputs are tested with `Invoke(Create(), (input1, input2, input3))`. `CreateModelInputTableStep` exercises a 3-way join across `Companies`, `Shuttles`, and `Reviews` — the tuple input shape extends IrisFUnit's single-input pattern.
- **[Options-bound Step testing](./src/SpaceflightsFUnit/Flows/DataScience/Steps/SplitDataStep.cs):** when a Step consumes a Catalog Item backed by `appsettings.json` configuration, the test constructs the options inline and passes them as part of the input tuple — the same shape FlowBuilder uses at runtime.
- **[Pragmatic coverage for opaque outputs](./src/SpaceflightsFUnit/Flows/Reporting/Steps/GeneratePassengerCapacityChartStep.cs):** Reporting Steps that produce chart objects get thinner coverage (1–2 tests each), since their outputs aren't amenable to value assertions.
- **[Item tests](./src/SpaceflightsFUnit/Catalogs/_01_Raw/Catalog.Raw.cs):** an `[FUnitItemTests(nameof(Companies))]` class nested in the Catalog binds the item to one fixture file per test (`[CsvFixture]`, `[JsonFixture]`) and declares each check's outcome by its label: `[Fails]`, `[Passes]`, `[Skips]`. A fixture that doesn't load fails its test, unless the test declares `[FailsToLoad]`.
- **Fixtures in another format:** [`PreprocessedCompanies`](./src/SpaceflightsFUnit/Catalogs/_02_Intermediate/Catalog.Intermediate.cs) is stored as Parquet and tested with JSON fixtures, and [`Shuttles`](./src/SpaceflightsFUnit/Catalogs/_01_Raw/Catalog.Raw.cs) is stored as Excel and tested with CSV fixtures. Stacked fixture attributes run one test case per file.
- **[Observations](./src/SpaceflightsFUnit/Catalogs/_02_Intermediate/Catalog.Intermediate.cs):** values an item records rather than passes or fails, asserted in a test body with `report.Observed<T>(label:)`.
- **[In-memory item tests](./src/SpaceflightsFUnit/Catalogs/_07_ModelOutput/Catalog.ModelOutput.cs):** `[FUnitItemTest]` evaluates the checks against rows or a single value built in the test (`Evaluate`, `EvaluateValue`), for edge cases that aren't worth a fixture file.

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
SpaceflightsFUnit/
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
    └── SpaceflightsFUnit/
        ├── Program.cs  # entry point
        ├── Catalogs/
        │   ├── _01_Raw/
        │   │   ├── Fixtures/
        │   │   │   ├── companies_blank_iata.csv
        │   │   │   ├── companies_duplicate_id.csv
        │   │   │   ├── companies_malformed_rating.csv
        │   │   │   ├── companies_missing_iata_column.csv
        │   │   │   ├── companies_typical.csv
        │   │   │   ├── reviews_duplicate_shuttle.csv
        │   │   │   ├── reviews_empty.csv
        │   │   │   ├── reviews_malformed_score.csv
        │   │   │   ├── reviews_typical.csv
        │   │   │   ├── shuttles_duplicate_id.csv
        │   │   │   ├── shuttles_malformed_price.csv
        │   │   │   ├── shuttles_typical.csv
        │   │   │   └── shuttles_unknown_flag.csv
        │   │   └── Schemas/
        │   │       ├── CompanySchema.cs
        │   │       ├── ReviewSchema.cs
        │   │       └── ShuttleSchema.cs
        │   ├── ...
        │   └── _08_Reporting/
        │       ├── Fixtures/
        │       │   ├── shuttle_capacity_report_duplicate_type.json
        │       │   └── shuttle_capacity_report_typical.json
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
