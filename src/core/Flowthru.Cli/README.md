# Flowthru.Cli

The standalone entry point for running Flowthru Flows from a `Main`. `RunStandaloneAsync` hosts
the DI container, parses command-line flags, dispatches to the requested Flow, renders each
Step's outcome to the console, and returns a process exit code — `0` on success, `1` on a Flow
failure, `2` on a usage error. Flags cover the common runner needs: list registered Flows, run
a single Flow by label, or slice the merged DAG with `--from` / `--to` / `--only`.

[![coverage](https://codecov.io/gh/chaoticgoodcomputing/flowthru/branch/main/graph/badge.svg?component=flowthru_cli)](https://codecov.io/gh/chaoticgoodcomputing/flowthru)

## Install

```bash
dotnet add package Flowthru.Cli
```

Hand `RunStandaloneAsync` a callback that registers the engine, a Catalog, and your Flows:

```csharp
public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(args, services =>
    {
        services.AddFlowthru(flowthru =>
        {
            flowthru.RegisterCatalog(sp => new Catalog(basePath));
            flowthru
                .RegisterFlow<Catalog>("DataProcessing", DataProcessingFlow.Create)
                .WithDescription("Preprocesses raw inputs into model-ready tables");
        });
    });
```

The callback runs against a fresh `IServiceCollection`, so the same `AddFlowthru(...)` wiring you
would use under any host works here unchanged.

A Catalog with several environments takes the two-argument callback. The CLI resolves the
environment once (`--env`, then `DOTNET_ENVIRONMENT`, then `ASPNETCORE_ENVIRONMENT`, then
`Development`) and passes the name in, so runs, `catalog list` and `check` all use the same one:

```csharp
public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(args, (services, environment) =>
        services.AddFlowthru(flowthru =>
            flowthru.RegisterCatalog<Catalog>().SelectEnvironment(environment)));
```

A name that matches no environment fails pre-flight with `FT3012` and lists the valid names.

## Checking stored data on demand

Checks declared with `at: CheckAt.OnDemand` run outside any Flow run, against what the
selected environment's stores hold. Schedule the command with cron or CI; it runs no Step:

```bash
dotnet run -- check --env Production                  # every item's on-demand checks
dotnet run -- check --env Production --item Companies --force
```

It exits `0` when every Error check passes, `1` when one fails, and `2` when `--item` names an
item no Flow uses. Passes are cached per item fingerprint in the cache manifest, so a check
re-runs only when the data, the check's label or condition text, or its `ttl:` window changes.
Code a condition *calls* (a helper method, a regex defined elsewhere) isn't part of that key:
after editing it, pass `--force` to re-run every check.

An Error check that fails on an item a Step writes marks that item invalid, adding the failure
to its mark if it already has one: readers refuse it from the next run, and the Step that writes
it re-runs. A check never clears a mark, even when everything passes. Only a Step rewriting the
item does, so data fixed by hand stays refused until its Step runs again. The command lists each
checked item still marked invalid (`⊘`). An input no Step writes is never marked.

## Upgrading recorded state

Durable state Flowthru recorded, such as which items are marked invalid, lives in each catalog's
recorded metadata. When an upgrade changes its version, runs fail pre-flight with FT3020 until
it's migrated:

```bash
dotnet run -- migrate                  # show the plan: each document, from → to, and its steps
dotnet run -- migrate --apply          # make it; safe to repeat
dotnet run -- migrate --catalog Spaceflights --apply
dotnet run -- migrate --all --apply    # every catalog (the default when there is only one)
```

It exits `0` when the plan is shown or applied, `1` when a document is blocked (newer,
unreadable, or missing an upgrader; nothing is written then), and `2` when a project with
several catalogs names neither `--catalog` nor `--all`.

## Cleaning up what runs created

Before a run writes an item, it creates the schema and table the item needs when they are
missing. Runs never drop anything, and a `--dry-run` creates nothing. A schema a run created is
recorded, with its object ID, in the recorded metadata; `clean` drops those:

```bash
dotnet run -- clean                       # show which recorded schemas it would drop; drops nothing
dotnet run -- clean --apply               # drop them
dotnet run -- clean --catalog Warehouse   # only the namespaces this catalog's items live in
dotnet run -- clean adopt Orders.Staging  # record the existing schema this item lives in
```

`clean` drops a schema only while its object ID matches the record, so one recreated under
the same name is refused and kept. A recorded schema that no longer exists is forgotten. A
schema no run created is kept, with a hint to `clean adopt` it. It exits `0` when the plan is
shown or applied, `1` when a schema is refused, a drop or adoption fails, or the recorded
metadata needs `flowthru migrate`, and `2` for an unknown catalog or item.
