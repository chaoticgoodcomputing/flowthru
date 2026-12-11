# SpaceflightsStagingSchema Advanced

> [!NOTE]
> How do I stage and audit writes to production tables in PostgreSQL, and clean up the schemas a pipeline created?

This project lands raw data in a `landing` schema, then writes the FK-constrained production tables in `public` through **staging items**: each write goes to a `staging` schema first, the item's checks audit it there, and only then does Flowthru publish it into `public`. Runs create the schemas and tables they need and never drop anything; `flowthru clean` drops the schemas runs created, and nothing else.

This project:

- Runs four Flows (DataProcessing → Conform → DataScience → Reporting) against PostgreSQL: a server you point it at, or PostgreSQL 17 in a Testcontainers container.
- Splits the database across three `DbContext`s, one per schema: [`LandingDbContext`](./Data/LandingDbContext.cs) (`landing`), [`StagingDbContext`](./Data/StagingDbContext.cs) (`staging`) and [`ProductionDbContext`](./Data/ProductionDbContext.cs) (`public`).
- Declares the production tables `.Staged(...)` in [`Catalog.Intermediate.Production.cs`](./Data/_02_Intermediate/Catalog.Intermediate.Production.cs), so a failed audit never reaches `public`.
- Filters FK-respecting subsets in dedicated [Conform Steps](./Flows/Conform/Steps/) before the database's foreign keys would reject them.
- Pushes joins and aggregations into SQL via `DbQuery.Project`, and publishes with one server-side `INSERT … SELECT`.

This is a reference example, not a template — `dotnet new` does not scaffold it. Assumes you've worked through [Spaceflights](../../starter/Spaceflights/) and [SpaceflightsEFCore](../../starter/SpaceflightsEFCore/). Modeled after [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)' Spaceflights tutorial.

## Getting Started

Point the example at a PostgreSQL database whose role may create schemas and tables, or have Docker on the host and it starts PostgreSQL 17 for the run (a fresh database each time).

```bash
export ConnectionStrings__Spaceflights="Host=localhost;Database=spaceflights;Username=…;Password=…"

nx run SpaceflightsStagingSchema                                  # run all Flows
nx run SpaceflightsStagingSchema -- --flows DataProcessing        # run a specific Flow
nx run SpaceflightsStagingSchema -- --dry-run                     # validate; creates nothing
nx run SpaceflightsStagingSchema -- clean                         # show which schemas clean would drop
nx run SpaceflightsStagingSchema -- clean --apply                 # drop them
```

The capacity report lands at [`Data/_08_Reporting/Datasets/shuttle_capacity_report.json`](./Data/_08_Reporting/Datasets/shuttle_capacity_report.json). End-to-end run on the real-data input set finishes in ~10 seconds; see the synthetic-seeding bullet under Concepts for scaling to bulk-throughput tests.

The tests in [`Tests/`](./Tests/StagingSchemaTests.cs) run the example against a real server: set `FLOWTHRU_PG_TEST_CONNSTRING` to one whose role may create databases, then `dotnet test`.

## Concepts

- **[Staged production items](./Data/_02_Intermediate/Catalog.Intermediate.Production.cs):** `ProductionCompanies`, `ProductionShuttles` and `ProductionReviews` are declared `.Staged(b => b.Using<StagingDbContext>().EFCoreQuery()…)`. A Conform Step writes the item as usual; Flowthru writes its staging item (`ProductionCompanies.Staging`, a table in `staging`), runs the item's `AfterWrite` checks there (`rating should be between 0 and 1`), and only if they pass adds a `Publish_ProductionCompanies` Step that copies the rows into `public`. Pre-flight prints how each item publishes.
- **[Runs only add](./Program.cs):** no schema or table is created in `Program.cs`. Before a run writes an item, Flowthru creates its schema and table if they are missing (with the tables its foreign keys need), and never drops, alters or empties one. A `--dry-run` creates nothing.
- **[`flowthru clean`](./Program.cs):** when a run creates a schema, it records the schema's PostgreSQL object ID in the recorded metadata (`.flowthru/metadata.json`). `clean` shows which recorded schemas it would drop; `clean --apply` drops them, checking each object ID again first, so a schema someone else recreated under the same name is refused. `public` existed before the run, so it is never recorded and never dropped. `clean adopt <item>` records an existing schema so `clean` may drop it.
- **[FK-conformant Conform Steps](./Flows/Conform/Steps/ConformShuttlesStep.cs):** the `Conform` Flow's three Steps filter their landed inputs to FK-respecting subsets before writing production. `landing` is the unconstrained scratchpad; `public` is the FK-clean system of record, enforced both by the C# filter and by the foreign keys declared in [`ProductionDbContext.OnModelCreating`](./Data/ProductionDbContext.cs). The keys cascade on delete, so a rerun can replace the companies the shuttles reference.
- **[Overwriting saves](./Data/_02_Intermediate/Catalog.Intermediate.Landing.cs):** the landing tables and the DataScience tables use `BulkSave.TruncateAndInsert`, and the production tables the default replace, so a rerun against the same database replaces what the last run wrote.
- **[`DbQuery.Project` for server-side composition](./Flows/DataScience/Steps/BuildModelInputTableStep.cs):** Steps return a deferred `DbQuery<T>` instead of materializing rows in C#. `BuildModelInputTableStep` composes a SQL JOIN over the three FK-clean production tables; the SQL fires only when `SplitData` iterates. [`ComparePassengerCapacityStep`](./Flows/Reporting/Steps/ComparePassengerCapacityStep.cs) does the same for a `GROUP BY` aggregation — no rows materialize in C# regardless of table size.
- **[Synthetic seeding for bulk-throughput tests](./Flows/DataProcessing/SeedingOptions.cs):** the DataProcessing Flow accepts a `SeedingOptions` config that synthesizes additional rows alongside the real Spaceflights CSVs, deterministically and FK-respecting. Defaults in [`appsettings.json`](./appsettings.json) under `Flowthru:Flows:DataProcessing:Seeding` are zero; override at the same path in `appsettings.Local.json`, setting `SyntheticCompanies`, `SyntheticShuttles`, and `SyntheticReviews` to scale up (e.g., 100k / 500k / 500k).

## Structure

### Diagram

<!-- flowthru:mermaid:start -->
#### DataProcessing

```mermaid
flowchart TB

    %% External Data Inputs
    Companies[("Companies")]
    Reviews[("Reviews")]
    SeedingOptions{{"SeedingOptions"}}
    Shuttles[("Shuttles")]

    subgraph DataProcessing["DataProcessing"]
        PreprocessCompanies["PreprocessCompanies"]
        StagingCompanies[("StagingCompanies<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        PreprocessShuttles["PreprocessShuttles"]
        StagingShuttles[("StagingShuttles<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        PreprocessReviews["PreprocessReviews"]
        StagingReviews[("StagingReviews<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
    end

    %% Service legend
    subgraph service_legend["services"]
        svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_32849_spaceflights["db:tcp://127.0.0.1:32849/spaceflights<br>• cap: ∞"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_32849_spaceflights serviceNode

    subgraph Promotion_ds["Promotion"]
        PromoteCompanies["PromoteCompanies"]
        PromoteReviews["PromoteReviews"]
        PromoteShuttles["PromoteShuttles"]
    end

    %% Edges
    Companies --> PreprocessCompanies
    SeedingOptions --> PreprocessCompanies
    PreprocessCompanies --> StagingCompanies
    Shuttles --> PreprocessShuttles
    SeedingOptions --> PreprocessShuttles
    PreprocessShuttles --> StagingShuttles
    Reviews --> PreprocessReviews
    SeedingOptions --> PreprocessReviews
    PreprocessReviews --> StagingReviews
    StagingCompanies --> PromoteCompanies
    StagingReviews --> PromoteReviews
    StagingShuttles --> PromoteShuttles

    classDef collapsed stroke-dasharray:5 5,fill:transparent
    class Promotion_ds collapsed
```

#### DataScience

```mermaid
flowchart TB

    %% External Data Inputs
    ModelOptions{{"ModelOptions"}}

    subgraph Promotion_us["Promotion"]
        ProductionCompanies[("ProductionCompanies<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        ProductionReviews[("ProductionReviews<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        ProductionShuttles[("ProductionShuttles<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
    end

    subgraph DataScience["DataScience"]
        BuildModelInputTable["BuildModelInputTable"]
        ProductionModelInputTableView[("ProductionModelInputTableView")]
        SplitData["SplitData"]
        XTrain[("XTrain<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        XTest[("XTest<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        TrainModel["TrainModel"]
        Regressor[("Regressor<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        EvaluateModel["EvaluateModel"]
        ModelMetrics[("ModelMetrics<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        ModelPredictions[("ModelPredictions<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
    end

    %% Service legend
    subgraph service_legend["services"]
        svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_32849_spaceflights["db:tcp://127.0.0.1:32849/spaceflights<br>• cap: ∞"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_32849_spaceflights serviceNode

    subgraph Reporting_ds["Reporting"]
        GenerateConfusionMatrixChart["GenerateConfusionMatrixChart"]
    end

    %% Edges
    ProductionShuttles --> BuildModelInputTable
    ProductionCompanies --> BuildModelInputTable
    ProductionReviews --> BuildModelInputTable
    BuildModelInputTable --> ProductionModelInputTableView
    ProductionModelInputTableView --> SplitData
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

    classDef collapsed stroke-dasharray:5 5,fill:transparent
    class Promotion_us,Reporting_ds collapsed
```

#### Promotion

```mermaid
flowchart TB

    subgraph DataProcessing_us["DataProcessing"]
        StagingCompanies[("StagingCompanies<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        StagingReviews[("StagingReviews<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        StagingShuttles[("StagingShuttles<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
    end

    subgraph Promotion["Promotion"]
        PromoteCompanies["PromoteCompanies"]
        ProductionCompanies[("ProductionCompanies<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        PromoteShuttles["PromoteShuttles"]
        ProductionShuttles[("ProductionShuttles<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
        PromoteReviews["PromoteReviews"]
        ProductionReviews[("ProductionReviews<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
    end

    %% Service legend
    subgraph service_legend["services"]
        svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_32849_spaceflights["db:tcp://127.0.0.1:32849/spaceflights<br>• cap: ∞"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_32849_spaceflights serviceNode

    subgraph DataScience_ds["DataScience"]
        BuildModelInputTable["BuildModelInputTable"]
    end

    subgraph Reporting_ds["Reporting"]
        ComparePassengerCapacity["ComparePassengerCapacity"]
        GeneratePassengerCapacityChart["GeneratePassengerCapacityChart"]
    end

    %% Edges
    StagingCompanies --> PromoteCompanies
    PromoteCompanies --> ProductionCompanies
    StagingShuttles --> PromoteShuttles
    ProductionCompanies --> PromoteShuttles
    PromoteShuttles --> ProductionShuttles
    StagingReviews --> PromoteReviews
    ProductionShuttles --> PromoteReviews
    PromoteReviews --> ProductionReviews
    ProductionShuttles --> BuildModelInputTable
    ProductionCompanies --> BuildModelInputTable
    ProductionReviews --> BuildModelInputTable
    ProductionShuttles --> ComparePassengerCapacity
    ProductionShuttles --> GeneratePassengerCapacityChart

    classDef collapsed stroke-dasharray:5 5,fill:transparent
    class DataProcessing_us,DataScience_ds,Reporting_ds collapsed
```

#### Reporting

```mermaid
flowchart TB

    %% External Data Inputs
    ConfusionMatrixOptions{{"ConfusionMatrixOptions"}}

    subgraph DataScience_us["DataScience"]
        ModelPredictions[("ModelPredictions<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
    end

    subgraph Promotion_us["Promotion"]
        ProductionShuttles[("ProductionShuttles<br>──<br>db:tcp://127.0.0.1:32849/spaceflights")]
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
        svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_32849_spaceflights["db:tcp://127.0.0.1:32849/spaceflights<br>• cap: ∞"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_32849_spaceflights serviceNode

    %% Edges
    ProductionShuttles --> ComparePassengerCapacity
    ComparePassengerCapacity --> ShuttleCapacityReport
    ProductionShuttles --> GeneratePassengerCapacityChart
    GeneratePassengerCapacityChart --> ShuttlePassengerCapacityChart
    ModelPredictions --> GenerateConfusionMatrixChart
    ConfusionMatrixOptions --> GenerateConfusionMatrixChart
    GenerateConfusionMatrixChart --> ConfusionMatrixChart

    classDef collapsed stroke-dasharray:5 5,fill:transparent
    class DataScience_us,Promotion_us collapsed
```
<!-- flowthru:mermaid:end -->

### Files

<!-- flowthru:filetree:start -->
```
SpaceflightsStagingSchema/
├── Program.cs  # entry point
├── Data/
│   ├── production.db
│   ├── ProductionCatalog.cs
│   ├── ProductionDbContext.cs
│   ├── RawCatalog.cs
│   ├── StagingCatalog.cs
│   ├── StagingDbContext.cs
│   ├── _01_Raw/
│   │   ├── Datasets/
│   │   │   ├── companies.csv
│   │   │   ├── NOTICE
│   │   │   ├── reviews.csv
│   │   │   └── shuttles.xlsx
│   │   └── Schemas/
│   │       ├── CompanySchema.cs
│   │       ├── ReviewSchema.cs
│   │       └── ShuttleSchema.cs
│   ├── ...
│   └── _08_Reporting/
│       ├── Datasets/
│       │   └── shuttle_capacity_report.json
│       └── Schemas/
│           └── ShuttleCapacityReport.cs
└── Flows/
    ├── DataProcessing/
    │   ├── SeedingOptions.cs
    │   ├── SyntheticDataSeeder.cs
    │   └── Steps/
    │       ├── PreprocessCompaniesStep.cs
    │       ├── PreprocessReviewsStep.cs
    │       └── PreprocessShuttlesStep.cs
    ├── DataScience/
    │   └── Steps/
    │       ├── BuildModelInputTableStep.cs
    │       ├── EvaluateModelStep.cs
    │       ├── SplitDataStep.cs
    │       └── TrainModelStep.cs
    ├── Promotion/
    │   └── Steps/
    │       ├── PromoteCompaniesStep.cs
    │       ├── PromoteReviewsStep.cs
    │       └── PromoteShuttlesStep.cs
    └── Reporting/
        └── Steps/
            ├── ComparePassengerCapacityStep.cs
            ├── CreateConfusionMatrixStep.cs
            └── GeneratePassengerCapacityChartStep.cs
```
<!-- flowthru:filetree:end -->
