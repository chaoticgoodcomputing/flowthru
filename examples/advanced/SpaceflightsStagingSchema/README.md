# SpaceflightsStagingSchema Advanced

> [!NOTE]
> How do I stage and audit writes to production tables in PostgreSQL, and clean up the schemas a pipeline created?

This project lands raw data in a `landing` schema, then writes the FK-constrained production tables in `public` through **staging items**: each write goes to the same table in a derived `public_staging` schema first, the item's checks audit it there, and only then does Flowthru publish it into `public`. Runs create the schemas and tables they need and never drop anything; `flowthru clean` drops the tables and schemas runs created, and nothing else.

This project:

- Runs four Flows (DataProcessing → Conform → DataScience → Reporting) against PostgreSQL: a server you point it at, or PostgreSQL 17 in a Testcontainers container.
- Splits the database across two `DbContext`s: [`LandingDbContext`](./src/SpaceflightsStagingSchema/Catalogs/LandingDbContext.cs) (`landing`) and [`ProductionDbContext`](./src/SpaceflightsStagingSchema/Catalogs/ProductionDbContext.cs) (`public`). The staging tables need no context of their own.
- Declares the production tables `.Staged()` in [`Catalog.Intermediate.Production.cs`](./src/SpaceflightsStagingSchema/Catalogs/_02_Intermediate/Catalog.Intermediate.Production.cs), so a failed audit never reaches `public`.
- Filters FK-respecting subsets in dedicated [Conform Steps](./src/SpaceflightsStagingSchema/Flows/Conform/Steps/) before the database's foreign keys would reject them.
- Pushes joins and aggregations into SQL via `DbQuery.Project`, and publishes with one server-side `INSERT … SELECT`.
- Keeps Flowthru's own state (recorded metadata and the cache manifest) in the same database, through the EF Core document store.

This is a reference example, not a template — `dotnet new` does not scaffold it. Assumes you've worked through [Spaceflights](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/Spaceflights/) and [SpaceflightsEFCore](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/SpaceflightsEFCore/). Modeled after [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)' Spaceflights tutorial.

## Getting Started

Point the example at a PostgreSQL database whose role may create schemas and tables, or have Docker on the host and it starts PostgreSQL 17 for the run (a fresh database each time).

```bash
export ConnectionStrings__Spaceflights="Host=localhost;Database=spaceflights;Username=…;Password=…"

dotnet run --project src/SpaceflightsStagingSchema                                  # run all Flows
dotnet run --project src/SpaceflightsStagingSchema -- --flows DataProcessing        # run a specific Flow
dotnet run --project src/SpaceflightsStagingSchema -- --dry-run                     # validate; creates nothing
dotnet run --project src/SpaceflightsStagingSchema -- clean                         # show which tables and schemas clean would drop
dotnet run --project src/SpaceflightsStagingSchema -- clean --apply                 # drop them
```

The capacity report lands at [`data/08_Reporting/shuttle_capacity_report.json`](./data/08_Reporting/shuttle_capacity_report.json). End-to-end run on the real-data input set finishes in ~10 seconds; see the synthetic-seeding bullet under Concepts for scaling to bulk-throughput tests.

The tests in [`Tests/`](./src/SpaceflightsStagingSchema/Tests/StagingSchemaTests.cs) run the example against a real server: set `FLOWTHRU_PG_TEST_CONNSTRING` to one whose role may create databases, then `dotnet test`.

Without Docker (a sandbox, or CI without a container runtime), nothing needs to start a container. `ConnectionStrings__Spaceflights` points `dotnet run` at your server, and `FLOWTHRU_PG_TEST_CONNSTRING` points the tests here and the repository's example run (`Flowthru.Tests.Examples`) at one. Each test run creates a fresh database on that server.

## Concepts

- **[Staged production items](./src/SpaceflightsStagingSchema/Catalogs/_02_Intermediate/Catalog.Intermediate.Production.cs):** `ProductionCompanies`, `ProductionShuttles` and `ProductionReviews` are declared `.Staged()`. A Conform Step writes the item as usual; Flowthru writes its staging item (`ProductionCompanies.Staging`), runs the item's `AfterWrite` checks there (for companies, `rating should be between 0 and 1`), and only if they pass runs a `Publish_ProductionCompanies` Step that copies the rows into `public`. Pre-flight prints how each item publishes: here a native copy, one `INSERT … SELECT` inside the database.
- **[Derived staging tables](./src/SpaceflightsStagingSchema/Catalogs/ProductionDbContext.cs):** the EF Core binding derives each staging item from the production item: the same table, through the same `ProductionDbContext`, in the schema `public_staging` (`{schema}_staging`). The staging table has production's columns and keys but none of its foreign keys, so a shuttle can be staged and audited before its company is checked against `public`; the keys are enforced when the rows are published. The example uses the derived form because its staging tables are the production tables somewhere else. Give the staging binding yourself, `.Staged(b => b.Using<OtherDbContext>().EFCoreQuery())`, only when staging lives where derivation can't put it: another database, or a table of another shape. `.WithStagingSchema("audit")` on the binding names the staging schema instead.
- **[Runs only add](./src/SpaceflightsStagingSchema/Program.cs):** no schema or table is created in `Program.cs`. Before a run writes an item, Flowthru creates its schema and table if they are missing (with the tables its foreign keys need), and never drops, alters or empties one. A `--dry-run` creates nothing.
- **[`flowthru clean`](./src/SpaceflightsStagingSchema/Program.cs):** when a run creates a schema or a table, it records its PostgreSQL object ID in the recorded metadata. `clean` lists each recorded table and schema it would drop; `clean --apply` drops the tables, then each schema left empty, checking each object ID again first, so one someone else recreated under the same name is never dropped. Nothing goes with `CASCADE`: a table no run created stays, and keeps its schema. On a fresh database `clean` drops every table the runs created, the production tables in `public` included, then `landing` and `public_staging`, and Flowthru's state table last; `public` existed before the run, so it stays. `clean adopt <item>` records an existing schema so `clean` may drop it once it is empty.
- **[Flowthru's state in PostgreSQL](./src/SpaceflightsStagingSchema/Catalogs/ProductionDbContext.cs):** the recorded metadata (the schemas runs created, invalid-item marks) and the cache manifest are rows of a `flowthru_state` table in `public`, not files beside the project, so every machine that runs the example against one database shares them. `ProductionDbContext` maps the table with one line, `modelBuilder.AddFlowthruState()`, and [`Program.cs`](./src/SpaceflightsStagingSchema/Program.cs) binds each document with `b.Json().Using<ProductionDbContext>().EFCoreDocument("metadata")`. The context has no migrations, so the first run that takes the state lock creates the table; a context whose migrations create it keeps it to itself. A run's state lock is a sibling row, `metadata.lock`. A run created the table, so `clean` drops it, last, after the records of everything else are removed from it.
- **[FK-conformant Conform Steps](./src/SpaceflightsStagingSchema/Flows/Conform/Steps/ConformShuttlesStep.cs):** the `Conform` Flow's three Steps filter their landed inputs to FK-respecting subsets before writing production. `landing` is the unconstrained scratchpad; `public` is the FK-clean system of record, enforced both by the C# filter and by the foreign keys declared in [`ProductionDbContext.OnModelCreating`](./src/SpaceflightsStagingSchema/Catalogs/ProductionDbContext.cs). The keys cascade on delete, so a rerun can replace the companies the shuttles reference. The cost: publishing companies empties `public`'s shuttles and reviews until their own publishes run, so a failed shuttle audit leaves them empty until a run passes. Each item is audited and published on its own; WAP doesn't make the three publishes one transaction.
- **[Overwriting saves](./src/SpaceflightsStagingSchema/Catalogs/_02_Intermediate/Catalog.Intermediate.Landing.cs):** the landing tables and the DataScience tables use `.WithBulkSave(BulkSave.TruncateAndInsert)`, and the production tables the default replace, so a rerun against the same database replaces what the last run wrote.
- **[`DbQuery.Project` for server-side composition](./src/SpaceflightsStagingSchema/Flows/DataScience/Steps/BuildModelInputTableStep.cs):** Steps return a deferred `DbQuery<T>` instead of materializing rows in C#. `BuildModelInputTableStep` composes a SQL JOIN over the three FK-clean production tables; the SQL fires only when `SplitData` iterates. [`ComparePassengerCapacityStep`](./src/SpaceflightsStagingSchema/Flows/Reporting/Steps/ComparePassengerCapacityStep.cs) does the same for a `GROUP BY` aggregation — no rows materialize in C# regardless of table size.
- **[Synthetic seeding for bulk-throughput tests](./src/SpaceflightsStagingSchema/Flows/DataProcessing/SeedingOptions.cs):** the DataProcessing Flow accepts a `SeedingOptions` config that synthesizes additional rows alongside the real Spaceflights CSVs, deterministically and FK-respecting. Defaults in [`appsettings.json`](./src/SpaceflightsStagingSchema/appsettings.json) under `Flowthru:Flows:DataProcessing:Seeding` are zero; override at the same path in `appsettings.Local.json`, setting `SyntheticCompanies`, `SyntheticShuttles`, and `SyntheticReviews` to scale up (e.g., 100k / 500k / 500k).

## Structure

### Diagram

<!-- flowthru:mermaid:start -->
#### Conform

```mermaid
flowchart TB

    subgraph DataProcessing_us["DataProcessing"]
        LandingCompanies[("LandingCompanies<br>──<br>db:tcp://localhost:5432/spaceflights")]
        LandingReviews[("LandingReviews<br>──<br>db:tcp://localhost:5432/spaceflights")]
        LandingShuttles[("LandingShuttles<br>──<br>db:tcp://localhost:5432/spaceflights")]
    end

    subgraph Conform["Conform"]
        ConformCompanies["ConformCompanies"]
        ProductionCompanies_Staging[("ProductionCompanies.Staging<br>──<br>db:tcp://localhost:5432/spaceflights")]
        Publish_ProductionCompanies["Publish_ProductionCompanies"]
        ProductionCompanies[("ProductionCompanies<br>──<br>db:tcp://localhost:5432/spaceflights")]
        ConformShuttles["ConformShuttles"]
        ProductionShuttles_Staging[("ProductionShuttles.Staging<br>──<br>db:tcp://localhost:5432/spaceflights")]
        Publish_ProductionShuttles["Publish_ProductionShuttles"]
        ProductionShuttles[("ProductionShuttles<br>──<br>db:tcp://localhost:5432/spaceflights")]
        ConformReviews["ConformReviews"]
        ProductionReviews_Staging[("ProductionReviews.Staging<br>──<br>db:tcp://localhost:5432/spaceflights")]
        Publish_ProductionReviews["Publish_ProductionReviews"]
        ProductionReviews[("ProductionReviews<br>──<br>db:tcp://localhost:5432/spaceflights")]
    end

    %% Service legend
    subgraph service_legend["services"]
        svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_55439_postgres["db:tcp://localhost:5432/spaceflights<br>• cap: ∞"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_55439_postgres serviceNode

    subgraph DataScience_ds["DataScience"]
        BuildModelInputTable["BuildModelInputTable"]
    end

    subgraph Reporting_ds["Reporting"]
        ComparePassengerCapacity["ComparePassengerCapacity"]
        GeneratePassengerCapacityChart["GeneratePassengerCapacityChart"]
    end

    %% Edges
    LandingCompanies --> ConformCompanies
    ConformCompanies --> ProductionCompanies_Staging
    ProductionCompanies_Staging --> Publish_ProductionCompanies
    Publish_ProductionCompanies -->|native| ProductionCompanies
    LandingShuttles --> ConformShuttles
    ProductionCompanies --> ConformShuttles
    ConformShuttles --> ProductionShuttles_Staging
    ProductionShuttles_Staging --> Publish_ProductionShuttles
    Publish_ProductionShuttles -->|native| ProductionShuttles
    LandingReviews --> ConformReviews
    ProductionShuttles --> ConformReviews
    ConformReviews --> ProductionReviews_Staging
    ProductionReviews_Staging --> Publish_ProductionReviews
    Publish_ProductionReviews -->|native| ProductionReviews
    ProductionShuttles --> BuildModelInputTable
    ProductionCompanies --> BuildModelInputTable
    ProductionReviews --> BuildModelInputTable
    ProductionShuttles --> ComparePassengerCapacity
    ProductionShuttles --> GeneratePassengerCapacityChart

    classDef collapsed stroke-dasharray:5 5,fill:transparent
    class DataProcessing_us,DataScience_ds,Reporting_ds collapsed
```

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
        LandingCompanies[("LandingCompanies<br>──<br>db:tcp://localhost:5432/spaceflights")]
        PreprocessShuttles["PreprocessShuttles"]
        LandingShuttles[("LandingShuttles<br>──<br>db:tcp://localhost:5432/spaceflights")]
        PreprocessReviews["PreprocessReviews"]
        LandingReviews[("LandingReviews<br>──<br>db:tcp://localhost:5432/spaceflights")]
    end

    %% Service legend
    subgraph service_legend["services"]
        svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_55439_postgres["db:tcp://localhost:5432/spaceflights<br>• cap: ∞"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_55439_postgres serviceNode

    subgraph Conform_ds["Conform"]
        ConformCompanies["ConformCompanies"]
        ConformReviews["ConformReviews"]
        ConformShuttles["ConformShuttles"]
    end

    %% Edges
    Companies --> PreprocessCompanies
    SeedingOptions --> PreprocessCompanies
    PreprocessCompanies --> LandingCompanies
    Shuttles --> PreprocessShuttles
    SeedingOptions --> PreprocessShuttles
    PreprocessShuttles --> LandingShuttles
    Reviews --> PreprocessReviews
    SeedingOptions --> PreprocessReviews
    PreprocessReviews --> LandingReviews
    LandingCompanies --> ConformCompanies
    LandingReviews --> ConformReviews
    LandingShuttles --> ConformShuttles

    classDef collapsed stroke-dasharray:5 5,fill:transparent
    class Conform_ds collapsed
```

#### DataScience

```mermaid
flowchart TB

    %% External Data Inputs
    ModelOptions{{"ModelOptions"}}

    subgraph Conform_us["Conform"]
        ProductionCompanies[("ProductionCompanies<br>──<br>db:tcp://localhost:5432/spaceflights")]
        ProductionReviews[("ProductionReviews<br>──<br>db:tcp://localhost:5432/spaceflights")]
        ProductionShuttles[("ProductionShuttles<br>──<br>db:tcp://localhost:5432/spaceflights")]
    end

    subgraph DataScience["DataScience"]
        BuildModelInputTable["BuildModelInputTable"]
        ProductionModelInputTableView[("ProductionModelInputTableView")]
        SplitData["SplitData"]
        XTrain[("XTrain<br>──<br>db:tcp://localhost:5432/spaceflights")]
        XTest[("XTest<br>──<br>db:tcp://localhost:5432/spaceflights")]
        TrainModel["TrainModel"]
        Regressor[("Regressor<br>──<br>db:tcp://localhost:5432/spaceflights")]
        EvaluateModel["EvaluateModel"]
        ModelMetrics[("ModelMetrics<br>──<br>db:tcp://localhost:5432/spaceflights")]
        ModelPredictions[("ModelPredictions<br>──<br>db:tcp://localhost:5432/spaceflights")]
    end

    %% Service legend
    subgraph service_legend["services"]
        svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_55439_postgres["db:tcp://localhost:5432/spaceflights<br>• cap: ∞"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_55439_postgres serviceNode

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
    class Conform_us,Reporting_ds collapsed
```

#### Reporting

```mermaid
flowchart TB

    %% External Data Inputs
    ConfusionMatrixOptions{{"ConfusionMatrixOptions"}}

    subgraph Conform_us["Conform"]
        ProductionShuttles[("ProductionShuttles<br>──<br>db:tcp://localhost:5432/spaceflights")]
    end

    subgraph DataScience_us["DataScience"]
        ModelPredictions[("ModelPredictions<br>──<br>db:tcp://localhost:5432/spaceflights")]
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
        svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_55439_postgres["db:tcp://localhost:5432/spaceflights<br>• cap: ∞"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_efcore_Npgsql_EntityFrameworkCore_PostgreSQL_tcp___127_0_0_1_55439_postgres serviceNode

    %% Edges
    ProductionShuttles --> ComparePassengerCapacity
    ComparePassengerCapacity --> ShuttleCapacityReport
    ProductionShuttles --> GeneratePassengerCapacityChart
    GeneratePassengerCapacityChart --> ShuttlePassengerCapacityChart
    ModelPredictions --> GenerateConfusionMatrixChart
    ConfusionMatrixOptions --> GenerateConfusionMatrixChart
    GenerateConfusionMatrixChart --> ConfusionMatrixChart

    classDef collapsed stroke-dasharray:5 5,fill:transparent
    class Conform_us,DataScience_us collapsed
```
<!-- flowthru:mermaid:end -->

### Files

<!-- flowthru:filetree:start -->
```
SpaceflightsStagingSchema/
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
    └── SpaceflightsStagingSchema/
        ├── Program.cs  # entry point
        ├── Catalogs/
        │   ├── LandingCatalog.cs
        │   ├── LandingDbContext.cs
        │   ├── ProductionCatalog.cs
        │   ├── ProductionDbContext.cs
        │   ├── RawCatalog.cs
        │   ├── _01_Raw/
        │   │   └── Schemas/
        │   │       ├── CompanySchema.cs
        │   │       ├── ReviewSchema.cs
        │   │       └── ShuttleSchema.cs
        │   ├── ...
        │   └── _08_Reporting/
        │       └── Schemas/
        │           └── ShuttleCapacityReport.cs
        ├── Flows/
        │   ├── Conform/
        │   │   └── Steps/
        │   │       ├── ConformCompaniesStep.cs
        │   │       ├── ConformReviewsStep.cs
        │   │       └── ConformShuttlesStep.cs
        │   ├── DataProcessing/
        │   │   ├── SeedingOptions.cs
        │   │   ├── SyntheticDataSeeder.cs
        │   │   └── Steps/
        │   │       ├── PreprocessCompaniesStep.cs
        │   │       ├── PreprocessReviewsStep.cs
        │   │       └── PreprocessShuttlesStep.cs
        │   ├── DataScience/
        │   │   └── Steps/
        │   │       ├── BuildModelInputTableStep.cs
        │   │       ├── EvaluateModelStep.cs
        │   │       ├── SplitDataStep.cs
        │   │       └── TrainModelStep.cs
        │   └── Reporting/
        │       └── Steps/
        │           ├── ComparePassengerCapacityStep.cs
        │           ├── CreateConfusionMatrixStep.cs
        │           └── GeneratePassengerCapacityChartStep.cs
        └── Tests/
            └── StagingSchemaTests.cs
```
<!-- flowthru:filetree:end -->
