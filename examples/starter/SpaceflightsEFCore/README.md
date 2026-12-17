# SpaceflightsEFCore Starter

> [!NOTE]
> How do I back my Catalog Items with a relational database via EFCore?

This project demonstrates persisting intermediate Catalog Items to a SQLite database via the `Flowthru.Extensions.EFCore` storage adapter — the same Spaceflights Flows, with file-backed Parquet swapped for EF-managed tables.

This project:

- Mirrors vanilla Spaceflights — same three Flows, Steps, and Schemas.
- Adds a `SpaceflightsDbContext`, registered via `AddDbContextFactory<>()` in DI, with the schema created lazily by `EnsureCreated()` on first run.
- Replaces file-backed Parquet Items in `02_Intermediate` and `03_Primary` with EFCore-backed Items bound in place with `.Bind(b => b.Using<SpaceflightsDbContext>().EFCoreQuery())` (and `.EFCoreTable()`, `.EFCoreEntity()`). `Using<TContext>()` resolves the registered context factory when the item binds, so the Catalog takes no context argument.
- Uses `.WithQuery()` to push predicates and ordering down to the database before materialization.
- Keeps the Schemas unchanged — no EF data annotations; entity configuration lives in `OnModelCreating`.

Assumes you've worked through [Spaceflights](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/Spaceflights). Modeled after [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)' Spaceflights tutorial.

## Getting Started

```bash
dotnet run --project src/SpaceflightsEFCore
```

First run creates an empty SQLite database at [`data/spaceflights.db`](./data/spaceflights.db) and stages the schema; subsequent runs reuse the same file. To start from a clean database, delete `data/spaceflights.db` before running. The capacity report lands at [`data/08_Reporting/shuttle_capacity_report.json`](./data/08_Reporting/shuttle_capacity_report.json).

## Concepts

- **[`DbContext` registration](./src/SpaceflightsEFCore/Program.cs):** the EF context is registered through `AddDbContextFactory<SpaceflightsDbContext>()` in DI. Step runs receive fresh contexts per operation via the factory pattern, with no shared change-tracker state across Steps.
- **[`SpaceflightsDbContext`](./src/SpaceflightsEFCore/Catalogs/SpaceflightsDbContext.cs):** declares `DbSet<T>` properties for each persisted Schema and configures entity mapping in `OnModelCreating` — shadow keys for owned types, JSON column conversions, and the SQLite connection string. `EnsureCreated()` (called once at startup) creates the schema if absent but does **not** migrate it on subsequent runs — schema changes require deleting the `.db` file.
- **[`b.Using<TContext>().EFCoreQuery()`](./src/SpaceflightsEFCore/Catalogs/_02_Intermediate/Catalog.Intermediate.cs):** Binding for collections that compose lazily over a `DbSet`. Use when downstream Steps may filter, sort, or join via `.WithQuery()` — the query composes against EF before iterating.
- **[`b.Using<TContext>().EFCoreTable()`](./src/SpaceflightsEFCore/Catalogs/_05_ModelInput/Catalog.ModelInput.cs):** Binding for fully-materialized tables. Use when a Step wants the entire table in memory as `IEnumerable<T>`.
- **[`b.Using<TContext>().EFCoreEntity()`](./src/SpaceflightsEFCore/Catalogs/_06_Models/Catalog.Models.cs):** Binding for singleton-row entities. Use for Items that are conceptually a single object — here, the trained model, persisted as one row in the `Models` table.
- **[`.WithQuery(q => ...)`](./src/SpaceflightsEFCore/Catalogs/_03_Primary/Catalog.Primary.cs):** composes an `IQueryable` modifier (filter, sort, project) onto an EFCore-backed Item before materialization. Lets Catalog Items push their query shape down to the database.
- **[Schemas without EF attributes](./src/SpaceflightsEFCore/Catalogs/_02_Intermediate/Schemas/PreprocessedCompanySchema.cs):** the Schema records carry only `[FlowthruSchema]` and serialization attributes — no `[Key]`, `[Required]`, or other EF data annotations. Entity configuration lives entirely in the `DbContext`.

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
        PreprocessedCompanies[("PreprocessedCompanies<br>──<br>db:/home/spelkington/Repos/cgc/flowthru/examples/starter/SpaceflightsEFCore/data/spaceflights.db/main")]
        PreprocessShuttles["PreprocessShuttles"]
        PreprocessedShuttles[("PreprocessedShuttles<br>──<br>db:/home/spelkington/Repos/cgc/flowthru/examples/starter/SpaceflightsEFCore/data/spaceflights.db/main")]
        CreateModelInputTable["CreateModelInputTable"]
        ModelInputTable[("ModelInputTable<br>──<br>db:/home/spelkington/Repos/cgc/flowthru/examples/starter/SpaceflightsEFCore/data/spaceflights.db/main")]
    end

    subgraph DataScience["DataScience"]
        SplitData["SplitData"]
        XTrain[("XTrain<br>──<br>db:/home/spelkington/Repos/cgc/flowthru/examples/starter/SpaceflightsEFCore/data/spaceflights.db/main")]
        XTest[("XTest<br>──<br>db:/home/spelkington/Repos/cgc/flowthru/examples/starter/SpaceflightsEFCore/data/spaceflights.db/main")]
        TrainModel["TrainModel"]
        Regressor[("Regressor<br>──<br>db:/home/spelkington/Repos/cgc/flowthru/examples/starter/SpaceflightsEFCore/data/spaceflights.db/main")]
        EvaluateModel["EvaluateModel"]
        ModelMetrics[("ModelMetrics<br>──<br>db:/home/spelkington/Repos/cgc/flowthru/examples/starter/SpaceflightsEFCore/data/spaceflights.db/main")]
        ModelPredictions[("ModelPredictions<br>──<br>db:/home/spelkington/Repos/cgc/flowthru/examples/starter/SpaceflightsEFCore/data/spaceflights.db/main")]
    end

    subgraph Reporting["Reporting"]
        ComparePassengerCapacity["ComparePassengerCapacity"]
        ShuttleCapacityReport[("ShuttleCapacityReport")]
        GeneratePassengerCapacityChart["GeneratePassengerCapacityChart"]
        ShuttlePassengerCapacityChart[("ShuttlePassengerCapacityChart")]
        GenerateConfusionMatrixChart["GenerateConfusionMatrixChart"]
        ConfusionMatrixChart[("ConfusionMatrixChart")]
    end

    %% Service legend
    subgraph service_legend["services"]
        svc_efcore_Microsoft_EntityFrameworkCore_Sqlite__home_spelkington_Repos_cgc_flowthru_examples_starter_SpaceflightsEFCore_data_spaceflights_db_main["db:/home/spelkington/Repos/cgc/flowthru/examples/starter/SpaceflightsEFCore/data/spaceflights.db/main<br>• cap: ∞"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_efcore_Microsoft_EntityFrameworkCore_Sqlite__home_spelkington_Repos_cgc_flowthru_examples_starter_SpaceflightsEFCore_data_spaceflights_db_main serviceNode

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
SpaceflightsEFCore/
├── data/
│   ├── spaceflights.db
│   ├── 01_Raw/
│   │   ├── companies.csv
│   │   ├── NOTICE
│   │   ├── reviews.csv
│   │   └── shuttles.xlsx
│   ├── ...
│   └── 08_Reporting/
│       └── shuttle_capacity_report.json
└── src/
    └── SpaceflightsEFCore/
        ├── Program.cs  # entry point
        ├── Catalogs/
        │   ├── SpaceflightsDbContext.cs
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
