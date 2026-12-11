---
status: accepted
contexts:
  - /src/core
  - /src/extensions
exemplars:
  - /src/core/Flowthru.Core/Flow/WriteAuditPublish.cs
  - /src/core/Flowthru.Core/Flow/PublishStep.cs
  - /src/core/Flowthru.Core/Data/Catalog/Medium.cs
  - /tests/core/Flowthru.Core.Tests/Flow/WriteAuditPublishTests.cs
---

# Write-audit-publish: an item's staging item is audited, then Core publishes it

A failed `AfterWrite` check ([0013](/src/core/docs/adr/0013-check-timing.md)) can withhold a write only when the item's binding stages it invisibly (a hidden file, a transaction). That staging lives inside one store and one step. Catalog Developers had no way to say "land this data somewhere nobody reads, judge it there, and only then make it the item's", which is the write-audit-publish (WAP) pattern data teams use for warehouses: across stores, across steps, inspectable when the audit fails. `SpaceflightsStagingSchema` hand-rolled it with an ephemeral schema and "promotion" steps.

## Decided

- **An item can have a staging item.** `.Staged()` on the anchor gives the item a staging item labelled `{Label}.Staging`. Its binding is derived from the item's own binding in the selected environment: the binding's medium half (or a store) implements `IStageableBinding<TSelf>` and returns its own type at the staging place. A local file stages at a file of the same name in a hidden `.staging` directory beside it. `.Staged()` compiles only when every environment's binding can derive one. `.Staged(b => …)` gives the staging binding explicitly and works with any binding. Either comes before `Bind`, once.
- **The staging item is a real catalog item.** It carries the item's checks, which audit what is written to it, and nothing else (no constraints, observations or built-in checks). It appears in the DAG, the cache, metadata and invalid marks under its own label. Flow Developers read it with `catalog.Orders.Staging()`; FT1414 rejects that call on an item not declared `.Staged()`.
- **Publishing is implicit.** `FlowBuilder.Build()` rewrites the flow: a step that writes a staged item writes its staging item instead (its outputs report the staging items, and its writes, `StepOutputs.Of` and `Item.Save`, are redirected while it runs), and Core adds one publish step after it, `Publish_{labels}`, whose inputs are the staging items and outputs the items. A step that writes a staging item explicitly, or through its in-place view (`catalog.Orders.Staging().InPlace()`), gets the same publish step. Writing a staged item through a view fails the build: the view can't be redirected. There is no `AddPublish`.
- **The audit is the staging item's checks, at their usual timings.** No new timing. An `AfterWrite` check that fails on the staging item fails the writing step, marks the staging item invalid (its data stays for inspection), and the publish step never runs. A staging item marked invalid is refused by the publish step, as by any reader. The item's checks are not run again after publishing.
- **Discard.** When a step that wrote staging items fails, every staging item it wrote and that isn't already marked is marked invalid with the check id `discarded`, naming the output that failed, so it is never published.
- **Publish is negotiated, with no I/O, and pre-flight reports the rung.** In order: *in-place commit* (the item's write mode is overwrite, and both bindings' medium halves are `IInPlacePublishBinding`s whose stores pair, for local files a rename on one volume); *native copy* (the staging item's bulk export pairs with the item's bulk import, staged when the item stages imports); *copy* through .NET (load the staging value and write it to the item, staged when the item's binding stages writes). A staging item whose binding doesn't overwrite fails pre-flight (FT3022): a second run would publish both runs' rows. An in-place commit moves the staging data, so the staging item no longer holds it and the writing step runs again next time.
- **Publishing several items follows the multi-output step policy.** One publish step per writing step publishes all its staging items: every pair is prepared out of sight first, then published in order inside one staged-write session (writes over one store share it). Across stores a failure leaves the items before it published, discards the rest, and logs the partial result through the run's logger.
- **Explicit staging wins over internal staging.** A staging item's own writes don't use its binding's internal staging (`IStagedWriteBinding` on an `IStagingMedium`). Internal staging stays an extension capability, hidden from Catalog Developers, that Core drives for ordinary items (stage, check, publish or discard) and for the copy rung of a publish.
- **Transient items.** `.Transient()` marks an item Core clears after a run that succeeds, and keeps when the run fails, for inspection. Its store must implement `ISupportsDelete`; a transient item the flow writes whose store can't delete fails pre-flight (FT3023). It is a declaration in code, not a CLI flag.
- **`Promote` is renamed `Publish`** throughout the staged-write surface (`IStagedWrite.Publish`, `IStagedMedium.Publish`).

## Considered options

- **An explicit `AddPublish(item)` step.** Rejected by the maintainer's ruling: the shorthand is implicit, so a Flow Developer never forgets to publish. A staging item written explicitly gets the same implicit step.
- **A `CheckAt.Audit` timing.** Withdrawn: the staging item's own `AfterWrite` checks are the audit. Timings stay universal; what differs is the guarantee a timing gives on a given binding.
- **`.Staging` as a C# 14 extension property, as the design sketched.** Not now: the catalog analyzers and their tests are built on Roslyn 4.12, which can't compile extension blocks, and every other view (`.AsStream()`, `.InPlace()`) is a method. `.Staging()` is a method.
- **Keep `.Staged()` as the opt-in for internal staged writes** ([0020](/src/core/docs/adr/0020-binding-capabilities.md)). Rejected: Catalog Developers see only the explicit form, and ordinary bindings already stage implicitly through their halves.
- **Re-run the item's checks after publishing.** Rejected: the staging item carries the same checks and they already judged the data; an in-place commit publishes the same bytes.
- **Stream rows for the copy rung.** Deferred: the copy loads the staging value whole. A row-streamed copy needs the row type, which the publish step doesn't have without reflection.

## Consequences

- **Catalog Developer:** `.Staged()` (or `.Staged(b => …)`) before `Bind` gives an item a staging item; its checks are the audit. `.Transient()` clears an intermediate after a successful run. A binding that can't derive staging makes `.Staged()` a compile error on that arm; give the staging binding explicitly instead. *(2026-12-11: amended by [0025](/src/core/docs/adr/0025-runs-only-add-clean-drops-what-runs-created.md). A run creates the schema and table a staging item lives in when they are missing, and records a schema it created; `flowthru clean` drops it later. Nothing a run creates is dropped by a run. `SpaceflightsStagingSchema` now stages its production tables through staging items.)*
- **Flow Developer:** write the item as usual; Core writes its staging item and publishes it. Read the staging item, or hand an engine its in-place view, with `catalog.Orders.Staging()`. `--dry-run` and the run log show each publish rung.
- **Extension Developer:** a binding offers derived staging by implementing `IStageableBinding<TSelf>` on its medium half (or store), and an in-place publish by implementing `IInPlacePublishBinding`, whose `ISupportsInPlacePublish` store says which staging stores it can take data from. A store that can delete implements `ISupportsDelete`. Extensions never decide when publishing happens or what is audited.
- **Core Developer:** the rewrite happens once, in `FlowBuilder.Build()`. Everything downstream (DAG, cache, pre-flight, honoring, read-only and constraint checks) sees the staging items as the writer's outputs and the publish step as the items' producer. Derived staging for EF Core and Npgsql tables, S3 objects and per-environment explicit staging are not built yet.
