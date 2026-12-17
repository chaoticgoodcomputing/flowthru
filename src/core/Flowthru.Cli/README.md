# Flowthru.Cli

The standalone entry point for running Flowthru Flows from a `Main`. `RunStandaloneAsync` hosts
the DI container, parses command-line flags, dispatches to the requested Flow, renders each
Step's outcome to the console, and returns a process exit code — `0` on success, `1` on a Flow
failure, `2` on a usage error (`check` has its own codes, below). Flags cover the common runner needs: list registered Flows, run
a single Flow by label, or slice the merged DAG with `--from` / `--to` / `--only` / `--exclude`.

Each command takes only its own flags, plus `--env` and `--help`: a flag another command takes
(`clean --apply --dry-run`, `check --only X`) is a usage error naming the flag and the command,
never silently ignored. An unknown `--flow` is a usage error listing the registered Flows, and
a slice pattern that matches no step or item fails pre-flight with `FT3016`.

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
`Development`) and passes the name in, so runs, `catalog list`, `catalog checks` and `check` all
use the same one:

```csharp
public static Task<int> Main(string[] args) =>
    FlowthruCli.RunStandaloneAsync(args, (services, environment) =>
        services.AddFlowthru(flowthru =>
            flowthru.RegisterCatalog<Catalog>().SelectEnvironment(environment)));
```

A name that matches no environment fails pre-flight with `FT3012` and lists the valid names.
`--env` given to a host whose catalogs select no environment (the one-argument callback) is a
usage error (exit `2`): it would change nothing.

## Listing the catalog

`catalog list` prints every registered catalog, the ones holding Flowthru's own state included,
and each item as the environment binds it. It builds no Flow, takes no lock and reads no data:

```bash
dotnet run --project src/Spaceflights -- catalog list --env Production
```

```text
Catalog 'Catalog', environment Production (16 items)

  Companies: IEnumerable<CompanySchema>
    Raw company data imported from external sources.
    binding      csv on local
      Root  Data = /srv/spaceflights  (← Flowthru:Roots:Data)
      Path  _01_Raw/companies.csv
    constraints  read-only
    metadata     grain = one row per company

  ModelInputTable: IEnumerable<ModelInputTableSchema>
    binding      efcore-table using IDbContextFactory<SpaceflightsDbContext>
      AllowEmpty  false
```

Each item shows its type, its `<summary>` and custom doc elements, its format and medium (or
store), each binding value after configuration overrides, its constraints, and its opt-ins
(`persistent`, `transient`, `staged`, …) with its staging item's binding. A value configuration set
names its key (`← Flowthru:Catalog:<Label>:<Key>`). A local file or directory under a root shows
the root's name and the directory it resolved to, with `(← Flowthru:Roots:<Name>)` when
configuration set the directory; an item on a root nothing binds is marked `✗`. A key configured
under an item that its binding doesn't read is flagged with `⚠` and the keys the binding reads, and
a configured `Flowthru:Catalog:<Label>` whose label names no item is flagged with `⚠` after the
catalogs. Both reach nothing, so a run fails pre-flight on them (`FT3017`); they are usually a
typo, or a key of another medium. An item whose binding can't be built is marked `✗` with the
reason; the rest are still listed, and the command exits `1`.

Secrets are never printed. A value whose key names a secret (one containing `password`, `pwd`,
`secret`, `token`, `credential`, `apikey`, `accesskey`, `accountkey`, `privatekey`,
`connectionstring`, `signature` or `authorization`) shows `[redacted]`, as does a value shaped
like a connection string (`Host=…;Password=…`), whatever its key. A URI keeps its scheme, host and
path, and its user information and query show `[redacted]`. A key configured but ignored is shown
without its value.

`catalog checks` prints each check's resolved timings in the environment instead: where it runs,
can run, or can't, with observations and resource checks:

```bash
dotnet run --project src/Spaceflights -- catalog checks --env Production
```

## Checking stored data on demand

Checks and observations whose `at:` includes `CheckAt.OnDemand` (for example
`at: CheckAt.Auto | CheckAt.OnDemand`) run outside any Flow run, against what the
selected environment's stores hold. Schedule the command with cron or CI; it runs no Step:

```bash
dotnet run --project src/Spaceflights -- check --env Production   # every item's on-demand checks
dotnet run --project src/Spaceflights -- check --env Production --item Companies --force
```

It exits with the number of checked items marked invalid when it finishes, so `0` means no
checked item is refused:

| Exit code | Meaning |
|---|---|
| `0` to `125` | That many items in scope (every item, or the `--item` selection) are marked invalid. Marks that were already there count, as do marks this check added. An Error resource check that fails marks every item in scope that a Step writes through that resource. It counts items, not failed checks, and stops at 125. |
| `255` | It couldn't check: a bad argument, an `--item` no Flow uses, Flows that don't build, recorded state a run would refuse, the state lock held by another operation (FT3030) or lost (FT4011), or an item whose stored data couldn't be loaded. This wins over a count. |

An Error check that fails on an input no Step writes is printed, but it isn't counted: nothing
marks or refuses that input. The same goes for an Error resource check whose resource binds only
such inputs. In cron, branch on the code:

```bash
dotnet run --project src/Spaceflights -- check --env Production
code=$?
case $code in
  0) ;;                                   # nothing refused
  255) echo "couldn't check" >&2 ;;
  *) echo "$code items are marked invalid" >&2 ;;
esac
```

Passes are cached per item fingerprint in the cache manifest, so a check
re-runs only when the data, the check's label or condition text, or its `ttl:` window changes.
Code a condition *calls* (a helper method, a regex defined elsewhere) isn't part of that key:
after editing it, pass `--force` to re-run every check.

An Error check that fails on an item a Step writes marks that item invalid, adding the failure
to its mark if it already has one: readers refuse it from the next run, and the Step that writes
it re-runs. A check never clears a mark, even when everything passes. Only a Step rewriting the
item does, so data fixed by hand stays refused until its Step runs again. The command lists each
checked item still marked invalid (`⊘`). An input no Step writes is never marked.

## The state lock

A run, `check`, `migrate --apply` and `clean` each take a lock on the recorded metadata they use,
so they never write it over one another. Runs share it with each other, but `check`, `migrate
--apply` and `clean --apply` / `clean adopt` hold it alone. A check therefore never judges an
item while a Step rewrites it.

An operation that finds the lock held is refused at once with FT3030, which names the holder.
Pass `--wait <timeout>` to wait for it instead:

```bash
dotnet run --project src/Spaceflights -- check --env Production --wait 5m   # 30s, 5m, 1h, 500ms or 00:05:00
dotnet run --project src/Spaceflights -- --wait 30s                         # a run waits for a check to finish
```

`--dry-run`, `migrate` and `clean` without `--apply`, `catalog list` and `catalog checks` take no
lock. A run
with `--validation-depth none` goes ahead unlocked, with a warning.

Each holder's entry lasts a lease, 30 seconds by default, and the holder renews it every third of
the lease. A crashed run therefore blocks the store for at most one lease, and the next operation
drops its entry. Each holder stamps its expiry with its own clock, so hosts sharing a store must
agree on the time to within two thirds of the lease. Set a longer lease for the host with
`ConfigureExecution(o => o.StateLockLease = …)`, or for one command with `--lease`:

```bash
dotnet run --project src/Spaceflights -- check --lease 2m   # 3s or more; tolerates clocks 80s apart
```

`unlock` shows who holds each lock and removes a holder by its id:

```bash
dotnet run --project src/Spaceflights -- unlock                                # show the holders; changes nothing
dotnet run --project src/Spaceflights -- unlock 3f9c1a2b7d4e --apply           # remove that holder, if its lease lapsed
dotnet run --project src/Spaceflights -- unlock --all --apply                  # remove every lapsed holder; reset an unreadable record
dotnet run --project src/Spaceflights -- unlock 3f9c1a2b7d4e --apply --force   # remove it even while its lease is live
```

`--apply` removes only holders whose lease lapsed. A holder whose lease is live is kept and
named, with what it is doing (a run that may yet save its invalid marks, a `clean` dropping
namespaces, …). A holder you remove with `--force` while it's still running keeps going and saves
its state, then fails with FT4011, and other operations got in meanwhile. `unlock` exits `0` when it
shows or removes the holders, `1` when a lock record can't be read or written or a live holder was
kept, and `2` when no lock is held by a holder you named.

The lock record sits beside the recorded-metadata document: `metadata.json.lock` for a local
file, `<key>.lock` for S3, and a row keyed `<key>.lock` for an EF Core document. A store that
can't hold one (an HTTP source) is refused with FT3031. Recorded metadata never lives in memory:
its store must persist (FT3033).

The lock record stays after a release: releasing rewrites it without its holder, and nothing
deletes it, `clean` included. It holds only who holds the lock and until when, so deleting it while
no operation runs is safe. It is machine state, not project source: the starter templates'
`.gitignore` ignore `.flowthru/` and `*.json.lock`, and a project that keeps its recorded metadata
elsewhere should ignore the lock there too.

The host says where that document lives. `UseRecordedMetadataStorage(b => b.Json().AtPath(…))`
keeps it in one place for every environment; `UseRecordedMetadataStorage(sp => …)` hands it a
catalog item whose `Bind` switches over the environment, so `--env Staging` and `--env
Production` each lock, check and migrate their own state. `UseCacheStorage` takes the same two
forms. Use the item form when each environment writes its own data.

## Upgrading recorded state

Durable state Flowthru recorded, such as which items are marked invalid, lives in each catalog's
recorded metadata. When an upgrade changes its version, runs fail pre-flight with FT3020 until
it's migrated:

```bash
dotnet run --project src/Spaceflights -- migrate                 # show the plan: each document, from → to, and its steps
dotnet run --project src/Spaceflights -- migrate --apply         # make it; safe to repeat
dotnet run --project src/Spaceflights -- migrate --catalog Spaceflights --apply
dotnet run --project src/Spaceflights -- migrate --all --apply   # every catalog (the default when there is only one)
```

It exits `0` when the plan is shown or applied, `1` when a document is blocked (newer,
unreadable, or missing an upgrader; nothing is written then) or the state lock is held, and
`2` when a project with several catalogs names neither `--catalog` nor `--all`.

## Cleaning up what runs created

Before a run writes an item, it creates the schema and table the item needs when they are
missing. Runs never drop anything, and a `--dry-run` creates nothing. Each table and schema a run
created is recorded, with its object ID, in the recorded metadata; `clean` drops exactly those:

```bash
dotnet run --project src/Spaceflights -- clean                        # list each recorded table and schema it would drop; drops nothing
dotnet run --project src/Spaceflights -- clean --apply                # drop the tables, then each schema left empty
dotnet run --project src/Spaceflights -- clean --catalog Warehouse    # only what this catalog's items use
dotnet run --project src/Spaceflights -- clean adopt Orders.Staging   # record the existing schema this item lives in
```

`clean --apply` drops the tables runs created first, wherever they live: a schema a run created,
an adopted schema, `public`, or a SQLite file. Then it drops each recorded schema that is empty
once they are gone. Nothing is dropped with `CASCADE`: a table no run created, in `public` or in
a recorded schema, survives, and a schema that still holds one is kept with its record, so a
later `clean` drops it once it is empty. Adopting a schema (`clean adopt`) never adopts the tables
in it. Flowthru's own state table, when a run created it, goes last, and only once the recorded
metadata it holds records nothing `clean` keeps.

The plan names each table and schema and what happens to it:

```text
⌫ drop table "staging"."orders" on tcp://db:5432/warehouse (Orders.Staging): created for Orders.Staging on 2026-12-11 09:30 UTC.
⌫ drop table "public"."orders" on tcp://db:5432/warehouse (Orders): created for Orders on 2026-12-11 09:30 UTC.
• keep schema "landing" on tcp://db:5432/warehouse (RawOrders): it still holds table "landing"."audit", which clean doesn't drop, so it is kept with its ownership record (created for RawOrders on 2026-12-11 09:30 UTC).
⌫ drop schema "staging" on tcp://db:5432/warehouse (Orders.Staging): created for Orders.Staging on 2026-12-11 09:30 UTC.
Nothing was dropped. Run with --apply to clean.
```

`clean` drops a table or schema only while its object ID matches the record, so one recreated
under the same name is never dropped: a schema is refused and kept, a table is kept and its
record removed. A recorded table or schema that no longer exists is forgotten. A schema no run
created is kept, with a hint to `clean adopt` it. It exits `0` when the plan is shown or
applied, `1` when something is refused, a drop or adoption fails, the recorded metadata needs
`flowthru migrate`, or the state lock is held, and `2` for an unknown catalog or item.
