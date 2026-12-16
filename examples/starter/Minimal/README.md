# Minimal Starter

> [!NOTE]
> How do I write my first Flowthru Flow?

This project demonstrates the smallest useful Flowthru Flow — Schema, Step, Catalog Item, and FlowBuilder connected end-to-end.

This project:

- Reads a CSV of names from `Data/names.csv`.
- Produces `"Hello, {name}!"` greetings into an intermediate file via `CreateHello`.
- Splits those into two final outputs — `"Goodbye, ..."` and `"So long, ..."` — via `TransformGreetings`.
- Keeps every Catalog Item in one `Catalog.cs` and every data file directly in `Data/`. [Spaceflights](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/Spaceflights) shows how a larger project splits both into numbered layers.

## Getting Started

```bash
dotnet run
```

The two final outputs land at [`Data/goodbyes.csv`](./Data/goodbyes.csv) and [`Data/solongs.csv`](./Data/solongs.csv).

## Concepts

- **[Step](./Program/Flows/Greetings/Steps/CreateHelloStep.cs):** a single logical unit of work, declared as a `[FlowthruStep]`-annotated factory. Minimal has two Steps in its one Flow.
- **[Schema](./Program/Data/Schemas/NameSchema.cs):** the typed shape of data, declared once and reused by both the producing Step and the Catalog Item that holds it. `NameSchema` is a single-field record — the smallest useful Schema.
- **[Catalog](./Program/Data/Catalog.cs):** the typed registry of Items in this project, all four in one file.
- **[Catalog Item](./Program/Data/Catalog.cs):** a named handle binding a value to its backing. `Names` is CSV-backed at `names.csv`.
- **[FlowBuilder](./Program/Flows/Greetings/GreetingsFlow.cs):** assembles Steps into a Flow via `FlowBuilder.CreateFlow(...).AddStep<...>(...)`. The Greetings Flow is the only one in this project — a two-Step chain with one input that fans out into two outputs.

## Structure

### Diagram

<!-- flowthru:mermaid:start -->
```mermaid
flowchart TB

    %% External Data Inputs
    Names[("Names")]

    subgraph Greetings["Greetings"]
        CreateHello["CreateHello"]
        HelloGreetings[("HelloGreetings")]
        TransformGreetings["TransformGreetings"]
        Goodbyes[("Goodbyes")]
        SoLongs[("SoLongs")]
    end

    %% Edges
    Names --> CreateHello
    CreateHello --> HelloGreetings
    HelloGreetings --> TransformGreetings
    TransformGreetings --> Goodbyes
    TransformGreetings --> SoLongs

```
<!-- flowthru:mermaid:end -->

### Files

<!-- flowthru:filetree:start -->
```
Minimal/
├── Data/
│   ├── goodbyes.csv
│   ├── hello_greetings.csv
│   ├── names.csv
│   └── solongs.csv
└── Program/
    ├── Program.cs  # entry point
    ├── Data/
    │   └── Schemas/
    │       ├── GoodbyeSchema.cs
    │       ├── GreetingSchema.cs
    │       ├── NameSchema.cs
    │       └── SoLongSchema.cs
    └── Flows/
        └── Greetings/
            └── Steps/
                ├── CreateHelloStep.cs
                └── TransformGreetingsStep.cs
```
<!-- flowthru:filetree:end -->
