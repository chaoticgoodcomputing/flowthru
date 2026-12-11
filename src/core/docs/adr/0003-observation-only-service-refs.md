---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core/Caching/CachePlanBuilder.cs
  - /src/core/Flowthru.Core.SourceGenerators/Step/StepMetadataGenerator.cs
---

# Cache-neutral service refs are a distinct case in the `ServiceDependency` closed sum

`ServiceDependency` now has a third sealed nested variant — `CacheNeutral(Type ServiceType)` — alongside `CSharp` and `External`. The cache planner ([CachePlanBuilder.cs:147](/src/core/Flowthru.Core/Caching/CachePlanBuilder.cs#L147)) skips refs of this variant when counting cache-affecting dependencies, so steps that declare only cache-neutral services (the canonical case is `ILogger` per [ADR-0001](/src/core/docs/adr/0001-step-logging-via-shared-ilogger.md)) remain cache-eligible and don't cascade uncacheability through their downstream consumers. DI resolution is identical to `CSharp` — the `ServiceType` is the lookup key against the host's `IServiceProvider` — but the planner treats the dep as cache-neutral because observation surfaces can't change the step's output values, only the IO timeline. Recognition happens at source-generation time: the `[FlowthruStep]` generator emits `ServiceDependency.CacheNeutral(...)` when a `Create()` parameter's fully-qualified type matches a hardcoded set (currently just `Microsoft.Extensions.Logging.ILogger`); a future per-parameter `[CacheNeutral]` attribute is the planned opt-in for user-defined observability services. The variant exists because the smart-caching planner's prior invariant — "any service dep makes a step uncacheable" — is correct for domain services whose state can change the step's output (e.g., `IRemoteTimeService`) but wrong for pure observation surfaces, and without the carve-out declaring a logger uncacheabilises every Flow in the workspace via the cascade rule.

The variant was originally named `ObservationOnly`. [ADR-0017](/src/core/docs/adr/0017-observations.md) renamed it `CacheNeutral`, after its effect on the planner, to free "observation" for the user-facing catalog-item API; the decision here is unchanged. (2026-12-11) The closed sum itself is `ServiceDependency`, renamed from `ServiceRef` by [ADR-0006](/src/core/docs/adr/0006-concurrency-conflict-relation-and-resource-profiles.md).

## Governed code

- `src/core/Flowthru.Core/Validation/Runtime/ServiceDependency.cs` — `CacheNeutral` variant definition
- `src/core/Flowthru.Core/Caching/CachePlanBuilder.cs` — cache planner skips cache-neutral refs
- `src/core/Flowthru.Core.SourceGenerators/Step/StepMetadataGenerator.cs` — source generator emits `CacheNeutral` for recognized types
- `tests/core/Flowthru.Core.Tests/Step/StepLoggerInjectionTests.cs` — verifies `ILogger` is registered as `CacheNeutral`
- `tests/core/Flowthru.Core.Tests/Caching/CachePlanBuilderTests.cs` — verifies cache-neutral carve-out in cache planning
