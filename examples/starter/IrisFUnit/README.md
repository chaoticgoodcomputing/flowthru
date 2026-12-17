# IrisFUnit Starter

> [!NOTE]
> How do I unit-test Flowthru Steps and Catalog Items with FUnit?

This project demonstrates co-locating unit tests with the Steps and Catalog Items they cover, using `Flowthru.FUnit`, with NUnit as the test runner.

This project:

- Mirrors vanilla Iris exactly — same Flows, Steps, Schemas, and Catalog.
- Adds a nested `Tests : FUnitContext` class inside each `*Step.cs` source file.
- Adds a nested `FUnitCatalogContext` class beside each Catalog Item that declares checks, to test those checks against small fixture files.
- Gates test classes behind a Debug-only `#if FUNIT_ENABLED` compilation flag, so Release builds carry no test code.
- Runs nine step tests across the four Steps, and 22 item tests across eight Catalog Items, via `dotnet test`.

Assumes you've worked through [Iris](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/Iris), which models [`kedro-org/kedro-starters`](https://github.com/kedro-org/kedro-starters)' Iris starter.

## Getting Started

```bash
dotnet run --project src/IrisFUnit   # run the Flows
dotnet test                          # run the FUnit step and item tests
```

The metrics file lands at [`data/08_Reporting/metrics.json`](./data/08_Reporting/metrics.json). Tests are discovered from the compiled Debug assembly — no separate test project.

## Concepts

- **[`FUnitContext`](./src/IrisFUnit/Flows/DataEngineering/Steps/SplitAndEncodeStep.cs):** the base class for FUnit test classes. Provides `Invoke()` (calls a Step's `Func` with tuple inputs), `Samples` (fluent test-data construction), and DI access. Each Step's nested `Tests` class inherits from it.
- **[`[FUnitStepTest]`](./src/IrisFUnit/Flows/DataScience/Steps/TrainModelStep.cs):** the attribute marking test methods. Takes the Step type as a parameter so the FUnit source generator can link the test to its Step at compile time.
- **[Test co-location](./src/IrisFUnit/Flows/):** each Step's tests nest inside the same `.cs` file as a `Tests : FUnitContext` class — no separate `*Tests.cs` file. All four `*Step.cs` files in `src/IrisFUnit/Flows/` follow this shape.
- **[Item tests](./src/IrisFUnit/Catalogs/_01_Raw/Catalog.Raw.cs):** an `[FUnitItemTests(nameof(IrisRaw))]` class nested in the Catalog. Each test loads one file from `Fixtures/` in place of the Item's own data, and names the checks that should fail on it with `[Fails]`.
- **[`#if FUNIT_ENABLED`](./src/IrisFUnit/IrisFUnit.csproj):** a Debug-only `DefineConstants` flag gating all test classes. In Release builds, the test code compiles out entirely.
- **[`Samples`](./src/IrisFUnit/Flows/DataScience/Steps/PredictStep.cs):** fluent builder for test fixtures. `Samples.Generate(n, factory)` and `Samples.Of(...)` produce ad-hoc data shaped to the input Schema, without snapshot files.
- **[`Invoke()`](./src/IrisFUnit/Flows/DataScience/Steps/EvaluateModelStep.cs):** helper that calls the Step's returned `Func` with the supplied tuple input — the same shape FlowBuilder uses at runtime.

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
IrisFUnit/
├── data/
│   ├── 01_Raw/
│   │   ├── iris.csv
│   │   └── iris.json
│   ├── ...
│   └── 08_Reporting/
│       └── metrics.json
└── src/
    └── IrisFUnit/
        ├── Program.cs  # entry point
        ├── Catalogs/
        │   ├── _01_Raw/
        │   │   ├── Fixtures/
        │   │   │   ├── iris_empty.json
        │   │   │   ├── iris_missing_species.json
        │   │   │   ├── iris_typical.json
        │   │   │   ├── iris_unknown_species.json
        │   │   │   └── iris_zero_petal_width.json
        │   │   └── Schemas/
        │   │       └── IrisRawSchema.cs
        │   ├── ...
        │   └── _08_Reporting/
        │       ├── Fixtures/
        │       │   ├── metrics_accuracy_as_percentage.json
        │       │   ├── metrics_all_zero.json
        │       │   └── metrics_typical.json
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
