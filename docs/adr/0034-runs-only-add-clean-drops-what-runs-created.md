---
status: accepted
contexts:
  - /src/core
  - /src/extensions
exemplars:
  - /src/core/Flowthru.Core/Data/Storage/ISupportsProvisioning.cs
  - /src/core/Flowthru.Core/State/RunProvisioning.cs
  - /src/core/Flowthru.Core/State/NamespaceCleaner.cs
  - /src/core/Flowthru.Core/State/StateStoreProvisioning.cs
  - /src/core/Flowthru.Core/State/RecordedMetadataTableOwnershipUpgrader.cs
  - /src/extensions/Flowthru.Extensions.EFCore/Data/Storage/EFCore/Internal/EFCoreProvisioning.cs
  - /tests/core/Flowthru.Core.Tests/State/ProvisioningAndCleanTests.cs
  - /tests/extensions/Flowthru.Extensions.EFCore.Npgsql.Tests/NpgsqlProvisioningTests.cs
  - /tests/extensions/Flowthru.Extensions.EFCore.Tests/EFCoreProvisioningTests.cs
---

# Runs only add; `flowthru clean` drops only what runs created

*(2026-12-11: moved here from Core's ADR directory, where it was number 0025, because Core and the extensions decide it together. Core leaves that number unused.)*

*(2026-12-11: amended. `clean --apply` and `clean adopt` hold the state lock on every recorded-metadata document in scope exclusively until they finish, so no run provisions into a namespace being dropped; planning takes no lock. See [0036](/docs/adr/0036-a-state-lock-keeps-runs-and-checks-apart.md).)*

EF Core's ephemeral resources (`UseEphemeralDatabase`, `UseEphemeralSchema`) created a database or schema before a run and dropped it after, `--dry-run` included, with no check that the run had created it. Pointed at an existing schema, a run, or a dry run, dropped it. `PreserveOnFailure` kept it only when the run failed. Write-audit-publish ([ADR-0033](/docs/adr/0033-write-audit-publish.md)) made staging an item, so the ephemeral resources' remaining job was creating and removing the places items live.

## Decided

- **The ephemeral resources are retired, not fixed.** `UseEphemeralDatabase`, `UseEphemeralSchema`, `EFCoreLifecycleExtensions`, their options and `PreserveOnFailure` are removed. `FlowResource` stays for resources that aren't storage (a Python runtime, a Sheets session).
- **Normal runs, `--dry-run` included, never drop anything.** A run that writes an item first asks the item's store to create what it is missing, through `ISupportsProvisioning.Provision`. Provisioning only adds (a schema, a table, the tables its foreign keys reference); it never drops, alters or empties. It runs before pre-flight, so pre-flight probes see what a run creates, and never on a dry run. A failure fails pre-flight with FT3024. A dry run's write-target probe passes for a table a run would create.
- **A namespace a run created is recorded with its object ID.** `Provision` reports the namespace it created (for PostgreSQL a schema) with the provider's identity for it (the schema's `pg_namespace` OID). Core records an ownership record in the recorded metadata ([core 0019](/src/core/docs/adr/0019-durable-state-apart-from-cache-and-migrated.md)), version 2, under `OwnedNamespaces`, keyed by the namespace's key (provider, data source and database, and schema; never credentials), in the document of the provisioned item's catalog. A namespace that already existed is not recorded. Version 1 documents are refused (FT3020) until `flowthru migrate` adds the empty section.
- **`flowthru clean` drops only recorded namespaces whose object ID still matches.** It plans by default and acts with `--apply`. For each namespace the catalogs' items live in: no record, kept (with a hint to adopt it); a record and the same object ID, dropped; a record and no namespace, the record is forgotten; a record and another object ID, refused and kept. The drop checks the object ID again inside the transaction that drops (the Iceberg `assert-table-uuid` precedent). `clean adopt <items>` records an existing namespace as Flowthru's and drops nothing.
- **One small public seam.** `ISupportsProvisioning` on a live store: `Namespace` (key and display, or `null` when the store has none Flowthru can own), `Provision()`, `IdentifyNamespace()` and `DropNamespace(expectedObjectId)`. Core decides when to provision, what to record and what clean may drop; the store only reports and acts.
- **EF Core provisions through the provider's own migration SQL,** creating only the missing tables (with their schema, indexes and foreign keys), so a database whose other tables exist still gets this one. Only PostgreSQL schemas are namespaces, and never `public`, `information_schema` or `pg_*`. Other relational providers get tables without ownership. A non-relational provider (InMemory) has nothing to create.

### Amendment (2026-12-11): staging tables

- **A derived staging table is provisioned without foreign keys.** A staging item over an EF Core table ([ADR-0033](/docs/adr/0033-write-audit-publish.md)) provisions its table, with its schema, columns, keys and indexes, but no foreign keys and none of the tables they reference. A child stages and is audited before its parents publish; the keys are enforced when the rows are published into the item's table.
- **A staging schema is a namespace like any other.** A PostgreSQL staging schema a run created (`{schema}_staging`, `staging`, or the one `WithStagingSchema` names) is recorded with its OID in the staging item's catalog, and `flowthru clean` drops it. One that existed before the run is not recorded and is kept.

### Amendment (2026-12-11): Flowthru's own state stores

- **A state store that provisions is provisioned by the operations that take the state lock.** Before a run that writes, `flowthru check`, `migrate --apply`, `clean --apply` or `clean adopt` writes its first lock record, the store of each recorded-metadata document it locks provisions, if it implements `ISupportsProvisioning`; never on a plan or a dry run. A failure refuses the operation (FT3024). A namespace it created is recorded in that document, in the catalog `(state)`, once the lock is held.
- **`clean` drops a state namespace last.** It considers the namespaces of the recorded-metadata documents in scope too, and orders a namespace holding one after the others, since dropping the rest writes to it. Dropping it removes the document, records included, so there is nothing left to forget.
- **Who creates the EF Core state table is the context's migrations' call.** A context with no migrations gets the table from Flowthru, like any table an item writes, and a PostgreSQL schema other than `public` it created for it is Flowthru's to drop. A context whose latest migration snapshot maps the table owns it: Flowthru never creates or drops it, and its store doesn't provision. A context with migrations that don't create it is refused before the run (FT3034): creating the table outside them would break the next migration that does.

### Amendment (2026-12-11): `clean` owns tables, not just schemas

The first rule recorded only namespaces and dropped each with `DROP SCHEMA … CASCADE`, so an adopted schema lost every table in it, including ones Flowthru never created, and a table a run created in `public` or a SQLite file was never Flowthru's to drop. Ownership is now per table, and nothing is dropped with what it holds.

- **Each table provisioning creates is recorded**, wherever it lives: a schema Flowthru created, an adopted schema, `public`, or a SQLite file. `Provision` reports each table it created with the provider's identity for it: a PostgreSQL table's `pg_class` OID, and a SQLite table's definition (the SHA-256 of its `CREATE TABLE` text), since SQLite has no object IDs. Core records them in the recorded metadata, version 4, under `OwnedTables`, keyed by the table's key (provider, data source and database, schema and table; never credentials). A table that already existed is never recorded. Other providers still get tables, without ownership.
- **`clean --apply` drops exactly what Flowthru owns**: each recorded table whose object ID still matches, explicitly, then each recorded namespace (created or adopted) whose object ID still matches and that is empty once those tables are gone. No drop cascades: `DROP TABLE` and `DROP SCHEMA` refuse what something else depends on, so a table no run created survives, and keeps its schema, which is kept with its record until a later `clean` finds it empty. Adopting a namespace never adopts the tables in it. Owned tables a foreign key links go in dependency order: a drop that fails is tried again after the others.
- **The plan lists each table and namespace** it would drop, keep or forget, and why: what a kept schema still holds, and which records keep a state table.
- **A table recreated outside Flowthru isn't Flowthru's.** Its object ID no longer matches, so it is kept and its record removed (a namespace in that case is still refused, since `clean adopt` can claim it again; nothing claims a table).
- **Flowthru's own state goes last, and only when settled.** A state table a run created is recorded in the document it holds (catalog `(state)`) and dropped after everything else, and only when that document would hold no record of something clean keeps and no recorded-metadata document outside the clean's scope shares the table. Otherwise it is kept, saying which records hold it.
- **Migrated records.** Version 3 recorded no tables, so the upgrade adds an empty `OwnedTables` section and marks each namespace a run created `TablesUnrecorded`. For such a namespace, while its object ID matches, `clean` treats the table each declared item writes in it as Flowthru's (the tables a run created there before), and keeps every other table in it. An adopted namespace isn't marked: its tables were never Flowthru's.
- **The seam grows by four members.** `ISupportsProvisioning` adds `Table`, `ListNamespace()`, `IdentifyTable(table)` and `DropTable(table, expectedObjectId)`; `DropNamespace` must refuse a namespace that isn't empty. Each drop checks the object ID again in the transaction that drops.
- **Rejected: keep `CASCADE` for schemas Flowthru created.** A table a user later put in such a schema would go with it, and safety comes first: `clean` never drops what Flowthru didn't create. **Rejected: ownership per table by name, or by a marker row.** The same reasons as for namespaces. **Rejected: adopting tables with `clean adopt`.** Adoption stays a namespace claim; a table no run created is never dropped.
- **Not covered yet:** a state table another project's documents share (rows `clean` can't see) is dropped with them when this project owns it; SQL Server and other providers' tables have no identity; a SQLite table recreated with the same definition can't be told apart.

## Considered options

- **Fix the ephemeral resources (skip on dry runs, check identity before dropping).** Rejected by the maintainer's ruling: a resource that drops at the end of every run is the wrong default once staging is an item, and fixing it would keep two ways to stage.
- **Ownership by name, or by a marker table inside the schema.** Rejected: a name can be recreated by someone else, and a marker inside the namespace is dropped with it and can be copied. A provider object ID is what the database guarantees.
- **Ownership records in the cache manifest.** Rejected: the cache can be deleted and rebuilt; which namespaces a run created can't be, so it is durable recorded metadata.
- **Drop owned namespaces on `--clean` during a run.** Rejected: dropping is a separate, explicit command, so no run ever drops anything.
- **Default interface members for the provisioning conveniences.** Ruled out: extension interfaces carry obligations only ([ADR-0030](/docs/adr/0030-extension-interfaces-carry-obligations-only.md)).

## Consequences

- **Catalog Developer:** no `EnsureCreated` or ephemeral resource in `Program.cs`; a run creates the schemas and tables its items write. Run `flowthru clean` to see what it would drop, `clean --apply` to drop it, and `clean adopt` for a namespace created before.
- **Flow Developer:** a dry run creates and drops nothing. A run never drops anything.
- **Extension Developer:** a store that can create where it writes implements `ISupportsProvisioning`; one whose provider gives namespaces a stable object ID reports `Namespace` and implements `IdentifyNamespace` and `DropNamespace` against it.
- **Core Developer:** provisioning sits between the state checks and pre-flight in `FlowthruService`; `NamespaceCleaner` is the clean engine the CLI renders.
- **Not covered yet:** SQL Server schemas (no namespace identity), local directories and S3 prefixes (no provisioning), a time-of-check window between the drop's object-ID check and `DROP SCHEMA` when another session recreates the schema concurrently, and records left for databases that no longer exist (a Testcontainers server per run).
