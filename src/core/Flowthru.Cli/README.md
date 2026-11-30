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
