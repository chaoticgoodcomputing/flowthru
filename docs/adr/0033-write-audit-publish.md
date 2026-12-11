---
status: accepted
contexts:
  - /src/core
  - /src/extensions
exemplars:
  - /src/core/Flowthru.Core/Flow/WriteAuditPublish.cs
  - /src/core/Flowthru.Core/Flow/PublishStep.cs
  - /src/core/Flowthru.Core/Data/Catalog/Medium.cs
  - /src/core/Flowthru.Core/Data/Catalog/StagingRequest.cs
  - /src/extensions/Flowthru.Extensions.EFCore/Data/Catalog/EFCoreBinding.cs
  - /tests/core/Flowthru.Core.Tests/Flow/WriteAuditPublishTests.cs
---

# Write-audit-publish: an item's staging item is audited, then Core publishes it

*(2026-12-11: moved here from Core's ADR directory, where it was number 0023, because Core and the extensions decide it together. Core leaves that number unused.)*

A failed `AfterWrite` check ([core 0013](/src/core/docs/adr/0013-check-timing.md)) can withhold a write only when the item's binding stages it invisibly (a hidden file, a transaction). That staging lives inside one store and one step. Catalog Developers had no way to say "land this data somewhere nobody reads, judge it there, and only then make it the item's", which is the write-audit-publish (WAP) pattern data teams use for warehouses: across stores, across steps, inspectable when the audit fails. `SpaceflightsStagingSchema` hand-rolled it with an ephemeral schema and "promotion" steps.

## Decided

- **An item can have a staging item.** `.Staged()` on the anchor gives the item a staging item labelled `{Label}.Staging`. Its binding is derived from the item's own binding in the selected environment: the binding's medium half (or a store) implements `IStageableBinding<TSelf>` and returns its own type at the staging place. A local file stages at a file of the same name in a hidden `.staging` directory beside it. `.Staged()` compiles only when every environment's binding can derive one. `.Staged(b => …)` gives the staging binding explicitly and works with any binding. Either comes before `Bind`, once. *(2026-12-11: amended below. The derivation returns any binding, not its own type.)*
- **The staging item is a real catalog item.** It carries the item's checks, which audit what is written to it, and nothing else (no constraints, observations or built-in checks). It appears in the DAG, the cache, metadata and invalid marks under its own label. Flow Developers read it with `catalog.Orders.Staging()`; FT1414 rejects that call on an item not declared `.Staged()`.
- **Publishing is implicit.** `FlowBuilder.Build()` rewrites the flow: a step that writes a staged item writes its staging item instead (its outputs report the staging items, and its writes, `StepOutputs.Of` and `Item.Save`, are redirected while it runs), and Core adds one publish step after it, `Publish_{labels}`, whose inputs are the staging items and outputs the items. A step that writes a staging item explicitly, or through its in-place view (`catalog.Orders.Staging().InPlace()`), gets the same publish step. Writing a staged item through a view fails the build: the view can't be redirected. There is no `AddPublish`.
- **The audit is the staging item's checks, at their usual timings.** No new timing. An `AfterWrite` check that fails on the staging item fails the writing step, marks the staging item invalid (its data stays for inspection), and the publish step never runs. A staging item marked invalid is refused by the publish step, as by any reader. The item's checks are not run again after publishing.
- **Discard.** When a step that wrote staging items fails, every staging item it wrote and that isn't already marked is marked invalid with the check id `discarded`, naming the output that failed, so it is never published.
- **Publish is negotiated, with no I/O, and pre-flight reports the rung.** In order: *in-place commit* (the item's write mode is overwrite, and both bindings' medium halves are `IInPlacePublishBinding`s whose stores pair, for local files a rename on one volume); *native copy* (the staging item's bulk export pairs with the item's bulk import, staged when the item stages imports); *copy* through .NET (load the staging value and write it to the item, staged when the item's binding stages writes). A staging item whose binding doesn't overwrite fails pre-flight (FT3022): a second run would publish both runs' rows. An in-place commit moves the staging data, so the staging item no longer holds it and the writing step runs again next time.
- **Publishing several items follows the multi-output step policy.** One publish step per writing step publishes all its staging items: every pair is prepared out of sight first, then published in order inside one staged-write session (writes over one store share it). Across stores a failure leaves the items before it published, discards the rest, and logs the partial result through the run's logger.
- **Explicit staging wins over internal staging.** A staging item's own writes don't use its binding's internal staging (`IStagedWriteBinding` on an `IStagingMedium`). Internal staging stays an extension capability, hidden from Catalog Developers, that Core drives for ordinary items (stage, check, publish or discard) and for the copy rung of a publish.
- **Transient items.** `.Transient()` marks an item Core clears after a run that succeeds, and keeps when the run fails, for inspection. Its store must implement `ISupportsDelete`; a transient item the flow writes whose store can't delete fails pre-flight (FT3023). It is a declaration in code, not a CLI flag. *(2026-12-11: amended below. `.Transient()` is a typed opt-in on the medium half.)*
- **`Promote` is renamed `Publish`** throughout the staged-write surface (`IStagedWrite.Publish`, `IStagedMedium.Publish`).

### Amendment (2026-12-11): a derived staging binding may be any binding

The maintainer ruled that Core has no opinion on where or how an extension stages: it offers the contract, and the extension fills it in. A derived staging binding may be a different binding.

- **Derivation returns a whole binding.** `IStageableBinding<TSelf>` is replaced by the non-generic `IStageableBinding`, whose `DeriveStaging<T>(StagingRequest<T>)` returns any `IBinding<T>`: another place on the same medium type, another medium, another format or another store. `StagingRequest<T>` carries the item's label, the staging label and the item's resolved binding; `OnMedium(medium)` re-homes a file binding's format on another medium, which is how `LocalMedium` stages under `.staging/` (`LocalMedium.StagingMedium()`). `.Staged()` still compiles only when every arm's medium half (or store) is an `IStageableBinding`. Core resolves the derived binding like any other (configuration overrides under the staging label, relative paths against the data root) and refuses, at bind time, a derivation that returns the item's own binding.
- **A store can publish natively.** A binding that is an `INativePublishBinding` builds an `ISupportsNativePublish` store. The native rung is now, in order: the item's store copies the staging store's data itself, when both sides offer native publish, the item overwrites and `CanPublishNativelyFrom` pairs them (no I/O); otherwise the bulk export into a bulk import. `StagePublishFrom` stages the copy out of sight and returns an `IStagedPublish` the publish step publishes or discards with the rest. The in-place and native rungs pair only when both sides offer them; the copy rung takes any readable staging item into any writable item, whatever their types.
- **EF Core and Npgsql tables derive a staging table.** The staging binding is the item's own binding over a factory of the same context type, built from the item's factory's options with the model moved to the staging table and cached under a key per placement. The item's table, and any root entity type sharing it, moves to `{schema}_staging` (`staging` when the model names no schema, or the schema `WithStagingSchema` gives) on a provider with schemas, and to `{table}_staging` in the same database on SQLite. A non-relational provider can't derive one and fails when the item binds, as does a context whose options replace the model customizer or cache-key factory, or that has no constructor taking its options. The native publish is a `DELETE` and an `INSERT … SELECT` of the shared columns between two tables in one database, inside the item store's staging transaction, on PostgreSQL and SQLite; other providers fall back to the copy rung.
- **Laws.** The `IStageableBinding` kit checks that a derivation is elsewhere, deterministic, I/O-free and leaves the item alone, and that a derivation pairs in place or natively when both sides offer it. The `INativePublishBinding` and `ISupportsNativePublish` kits check pairing (never with itself or a foreign store), that a staged publish is invisible until published, and that discard leaves the store as it was.

### Amendment (2026-12-11): `.Transient()` is a typed opt-in on a medium half that deletes

The maintainer ruled that an item's capabilities come only from its declaration, never from its storage adapter's type. Deleting a transient item was the last thing Core read off the adapter (`_storage is ISupportsDelete`).

- **`.Transient()` requires an `IDeletableBinding` on every arm's medium half (or store).** `CreateDelete(context)` builds the `ISupportsDelete` Core runs after a run that succeeds, for the same place the binding's adapter stores. An arm that can't delete is CS0029 at the declaration, as with `.Persistent()`. `LocalMedium` implements it.
- **Like every opt-in, it comes before `Bind`.** It was a trait any anchor could set, after `Bind` too. FT1417 reports one declared after `Bind`, and its fix moves it.
- **An in-memory item can't be transient.** A memory binding has no halves, and its data goes with the run anyway.
- **FT3023 stays, narrower.** It reports a transient item the flow writes whose declared delete declines in the selected environment (`CanDelete` is `false`), found with no I/O at every depth.

## Considered options

- **An explicit `AddPublish(item)` step.** Rejected by the maintainer's ruling: the shorthand is implicit, so a Flow Developer never forgets to publish. A staging item written explicitly gets the same implicit step.
- **A `CheckAt.Audit` timing.** Withdrawn: the staging item's own `AfterWrite` checks are the audit. Timings stay universal; what differs is the guarantee a timing gives on a given binding.
- **`.Staging` as a C# 14 extension property, as the design sketched.** Not now: the catalog analyzers and their tests are built on Roslyn 4.12, which can't compile extension blocks, and every other view (`.AsStream()`, `.InPlace()`) is a method. `.Staging()` is a method.
- **Keep `.Staged()` as the opt-in for internal staged writes** ([core 0020](/src/core/docs/adr/0020-binding-capabilities.md)). Rejected: Catalog Developers see only the explicit form, and ordinary bindings already stage implicitly through their halves.
- **Re-run the item's checks after publishing.** Rejected: the staging item carries the same checks and they already judged the data; an in-place commit publishes the same bytes.
- **Stream rows for the copy rung.** Deferred: the copy loads the staging value whole. A row-streamed copy needs the row type, which the publish step doesn't have without reflection.

- **`.Transient()` checked at pre-flight against the selected environment's store** (2026-12-11). Rejected: it reported only the environment being run, and read the capability off the adapter's type. A typed requirement reports every environment at the declaration.

## Consequences

- **Catalog Developer:** `.Staged()` (or `.Staged(b => …)`) before `Bind` gives an item a staging item; its checks are the audit. `.Transient()` clears an intermediate after a successful run. A binding that can't derive staging makes `.Staged()` a compile error on that arm; give the staging binding explicitly instead. *(2026-12-11: amended by [ADR-0034](/docs/adr/0034-runs-only-add-clean-drops-what-runs-created.md). A run creates the schema and table a staging item lives in when they are missing, and records a schema it created; `flowthru clean` drops it later. Nothing a run creates is dropped by a run. `SpaceflightsStagingSchema` now stages its production tables through staging items.)*
- **Flow Developer:** write the item as usual; Core writes its staging item and publishes it. Read the staging item, or hand an engine its in-place view, with `catalog.Orders.Staging()`. `--dry-run` and the run log show each publish rung.
- **Extension Developer:** a binding offers derived staging by implementing `IStageableBinding<TSelf>` on its medium half (or store), and an in-place publish by implementing `IInPlacePublishBinding`, whose `ISupportsInPlacePublish` store says which staging stores it can take data from. A store that can delete implements `ISupportsDelete`. Extensions never decide when publishing happens or what is audited. *(2026-12-11: amended above. A binding offers derived staging by implementing `IStageableBinding` and returning any binding, and a store copy by implementing `INativePublishBinding`.)*
- **Core Developer:** the rewrite happens once, in `FlowBuilder.Build()`. Everything downstream (DAG, cache, pre-flight, honoring, read-only and constraint checks) sees the staging items as the writer's outputs and the publish step as the items' producer. Derived staging for S3 objects and per-environment explicit staging are not built yet. *(2026-12-11: EF Core and Npgsql tables derive staging tables, amended above. SQL Server tables stage but publish through the copy rung.)*
