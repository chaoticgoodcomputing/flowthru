# SpaceflightsHybridCatalog Advanced

> [!NOTE]
> How do I swap data backends at startup without rewriting my Flows?

This project demonstrates a single Catalog whose Items run against either file-backed (Parquet/JSON) or EFCore-backed (SQLite) storage. The selected environment picks a case of [`Deployment`](./src/SpaceflightsHybridCatalog/Catalogs/Deployment.cs) at startup.

This project:

- Declares the environments once, as a closed set: an abstract `Deployment` record with nested `Development`, `Staging`, and `Production` cases. Flowthru's analyzers make a switch over it exhaustive, the way a C# union would be.
- Declares each Item once, in the layer partials, with its label, type, quality checks, *and* binding. Items that are stored the same way everywhere use `.Bind(b => …)`. Items that differ use `.Bind((env, b) => env switch { … })`, and the compiler checks that every switch handles every environment.
- Keeps the *shape* of a binding in code (Parquet in Development, EFCore in Staging and Production) and its *values* in configuration: the connection string, and optional path overrides under `Flowthru:Catalog:<Label>`. Ops can repoint a dataset or database through appsettings or environment variables without a rebuild.
- Keeps all three Flows and their Steps byte-identical to vanilla Spaceflights. They depend on `Catalog`, which no longer has subclasses.

This is a reference example, not a template — `dotnet new` does not scaffold it. Assumes you've worked through [Spaceflights](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/Spaceflights/) and [SpaceflightsEFCore](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/SpaceflightsEFCore/). Modeled after [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)' Spaceflights tutorial.

## Getting Started

```bash
dotnet run --project src/SpaceflightsHybridCatalog                                      # Development — file-backed (default)
DOTNET_ENVIRONMENT=Staging dotnet run --project src/SpaceflightsHybridCatalog           # Staging — EFCore-backed, separate database
dotnet run --project src/SpaceflightsHybridCatalog -- --env Production                  # Production — EFCore-backed
```

The environment comes from the `--env` flag, then `DOTNET_ENVIRONMENT`, then `ASPNETCORE_ENVIRONMENT` (for hosts that embed Flowthru in an ASP.NET Core app). With none of them set, it's `Development`, so the first form lands on the file-backed branch.

In Staging or Production, first run creates an empty SQLite database via `EnsureCreated()`, at the path named by `ConnectionStrings:Spaceflights` in [`appsettings.Staging.json`](./src/SpaceflightsHybridCatalog/appsettings.Staging.json) or [`appsettings.Production.json`](./src/SpaceflightsHybridCatalog/appsettings.Production.json). Override it without editing either file with `ConnectionStrings__Spaceflights="Data Source=/somewhere/else.db"`. In either mode, the capacity report lands at [`data/08_Reporting/shuttle_capacity_report.json`](./data/08_Reporting/shuttle_capacity_report.json).

## Concepts

- **[Environments as a closed set](./src/SpaceflightsHybridCatalog/Catalogs/Deployment.cs):** `Development`, `Staging`, and `Production` are plain marker records nested in `Deployment`. They carry no dependencies, so Flowthru can evaluate every environment's bindings without connecting to anything, for pre-flight checks, `catalog list`, and metadata.
- **[Bindings on the Item](./src/SpaceflightsHybridCatalog/Catalogs/_02_Intermediate/Catalog.Intermediate.cs):** each Item says where it lives in every environment, next to its checks. `Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreQuery()` shares an arm without a `_` discard, so adding a fourth environment still makes every divergent Item ask for a decision.
- **[Checks that hold in every environment](./src/SpaceflightsHybridCatalog/Catalogs/_02_Intermediate/Catalog.Intermediate.cs):** "ids should be unique" on `PreprocessedCompanies` is enforced by the SQLite primary key in Staging and Production, but a Parquet file enforces nothing. Declaring the check on the Item gives Development the same guarantee.
- **[Binding descriptions, not adapters](./src/SpaceflightsHybridCatalog/Catalogs/Catalog.cs):** a binding arm returns a description (store kind, location, context type). Only the selected environment's description becomes a live adapter, and the `DbContextFactory` is resolved from DI only then.
- **[Configuration for values](./src/SpaceflightsHybridCatalog/Program.cs):** the connection string comes from `ConnectionStrings:Spaceflights`; file paths can be overridden with `Flowthru:Catalog:<Label>:Path`. Environment variables override every JSON file.
- **[Environment selection](./src/SpaceflightsHybridCatalog/Program.cs):** `FlowthruCli.RunStandaloneAsync(args, (services, environment) => …)` hands `ConfigureServices` the resolved environment, which picks the appsettings file and goes to `RegisterCatalog<Catalog>().SelectEnvironment(environment)`. `--env Prod` (no such case) fails pre-flight with FT3012, listing the valid names. EFCore connection and model checks come from the EFCore bindings as resource checks, so `Program.cs` has no verification block: they run once, and only in the environments that bind an item to EFCore.
- **[Split serialization for the same Schema field](./src/SpaceflightsHybridCatalog/Catalogs/_01_Raw/Schemas/ShuttleSchema.cs):** `CheckStatus` is a single enum with two on-disk representations — `[SerializedEnum("t"/"f")]` rounds it through CSV cells, and the [`DbContext`'s `HasConversion<string>()`](./src/SpaceflightsHybridCatalog/Catalogs/SpaceflightsDbContext.cs) stores it as the enum member name in SQLite. The Schema is the single source of truth for the in-memory type; only the format-side attributes differ between backends, so domain code (Steps, downstream Schemas) stays format-agnostic.
- **[State per environment](./src/SpaceflightsHybridCatalog/Catalogs/StateCatalog.cs):** the cache manifest and recorded metadata are items of a small `StateCatalog` whose `Bind` switches over `Deployment`: `.flowthru/` under `data/` in Development, `.flowthru/staging/` and `.flowthru/production/` in the others. [`Program.cs`](./src/SpaceflightsHybridCatalog/Program.cs) hands them to `UseCacheStorage(sp => …)` and `UseRecordedMetadataStorage(sp => …)`, so a Staging run's cache never says Production's tables are current. A store that's the same in every environment would use the binding form, `UseCacheStorage(b => b.Json().AtPath(…))`, as [SpaceflightsStagingSchema](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/advanced/SpaceflightsStagingSchema/) does.
- **[Environment-keyed appsettings](./src/SpaceflightsHybridCatalog/appsettings.Development.json):** standard ASP.NET Core `appsettings.<Environment>.json` conventions apply — [development settings](./src/SpaceflightsHybridCatalog/appsettings.Development.json) lower the log level for iteration, [staging](./src/SpaceflightsHybridCatalog/appsettings.Staging.json) and [production settings](./src/SpaceflightsHybridCatalog/appsettings.Production.json) name the database and silence noisy EFCore warnings. Environment selection and the host configuration both key off the same resolved environment name.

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
SpaceflightsHybridCatalog/
├── data/
│   ├── spaceflights.db
│   ├── spaceflights.staging.db
│   ├── 01_Raw/
│   │   ├── companies.csv
│   │   ├── NOTICE
│   │   ├── reviews.csv
│   │   └── shuttles.xlsx
│   ├── ...
│   └── 08_Reporting/
│       └── shuttle_capacity_report.json
└── src/
    └── SpaceflightsHybridCatalog/
        ├── Program.cs  # entry point
        ├── Catalogs/
        │   ├── Deployment.cs
        │   ├── SpaceflightsDbContext.cs
        │   ├── StateCatalog.cs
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
