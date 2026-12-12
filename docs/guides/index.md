---
title: Guides
description: Goal-oriented recipes for accomplishing a specific task with Flowthru — assumes you already know the basics from the tutorial.
review: draft
---

Guides are **task-oriented**: focused recipes for getting a specific job done. Unlike the tutorial, they assume you already know the basics and want the shortest path to a result. Each guide answers a single "how do I…?" question.

## What's here

- **[Constraining Catalog Entries](constraining-catalog-entries/)** — declare an item read-only, write-only, capacity-limited or persistent, so the build or pre-flight catches a flow that breaks the rule rather than the run.
- **[Auditing Data Before Publishing It](write-audit-publish/)** — give an item a staging item, so a step's output is checked out of sight and published only when its checks pass; clear transient intermediates after a run.
- **[Customizing Schema Property Types](customizing-schema-property-types/)** — use `IScalar` to let custom types (newtypes, value objects, strong-typed IDs) appear as columns in a flat schema.
- **[Slicing Flows](slicing-pipelines/)** — run subsets of a Flow with `--from`, `--to`, and `--only` for testing and debugging.
- **[Using EFCore Catalog Entries](using-efcore-catalog-entries/)** — back catalog entries with a relational database instead of files.
- **[Upgrading from EFCore.Bulk](upgrading-from-efcore-bulk/)** — move `BulkSave.*` saves and `BulkSink` from the retired `Flowthru.Extensions.EFCore.Bulk` package to the EF Core extension's `.WithBulkSave(…)`.
- **[Upgrading to Bindings and Checks](upgrading-to-bindings-and-checks/)** — release notes: every breaking and user-visible change in the catalog bindings and checks release, and what to do about each.

### Advanced

- **[Deploying a Flow in a Container](advanced/container-deployment/)** — package and run a Flow in a container image.
- **[Custom Metadata Providers](advanced/metadata-providers/)** — emit your own run metadata alongside the built-in JSON and Mermaid providers.
- **[Using Flowthru as a Service Dependency](advanced/service-integration/)** — host Flowthru inside a longer-running application.

## Where to start

If you're new, work through the [Spaceflights tutorial](/docs/tutorials/spaceflights/) first — the guides assume that grounding. For the reasoning behind these tasks, see the [Explanation](/docs/explanation/) section.
