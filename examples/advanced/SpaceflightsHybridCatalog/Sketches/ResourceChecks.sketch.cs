// SKETCH — open question 9 (resource-level checks deduped by dependency).
// Illustration only; never compiled. See /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.
#if FLOWTHRU_PROTOTYPE_ILLUSTRATION

// ─────────────────────────────────────────────────────────────────────────────
// The problem
// ─────────────────────────────────────────────────────────────────────────────
//
// In Staging/Production, eight Hybrid items bind to SpaceflightsDbContext.
// Some checks are about that *shared resource*, not any one item:
//
//   - "database should be reachable"                 (was VerifyEFCoreConnection)
//   - "database schema should match the EF model"    (was VerifyEFCoreConfiguration)
//
// Running them per item means eight connection probes and eight identical
// failures. They should run once, and every dependent item should know.
//
// The key already exists: bindings report the services they need as
// `ServiceDependency` values (a closed sum in Core: CSharp(Type) | External).
// Two bindings that need the same DbContext factory report equal values, so
// "same resource" is plain equality.

// ─────────────────────────────────────────────────────────────────────────────
// 1. Catalog developers: nothing to write
// ─────────────────────────────────────────────────────────────────────────────
//
// The Hybrid catalog stays exactly as it is:
//
//   Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreQuery(),
//
// The EFCore binding description contributes the resource checks. If the
// selected environment binds no item to EFCore (Development), the checks
// never appear.

// ─────────────────────────────────────────────────────────────────────────────
// 2. Extension authors: a binding description contributes resource checks
// ─────────────────────────────────────────────────────────────────────────────

namespace Flowthru.Extensions.EFCore
{
  public sealed record EFCoreQueryBinding<TRow, TContext> : IBindingDescription<IEnumerable<TRow>>
    where TContext : DbContext
  {
    // Already exists in spirit today (IHasServiceDependencies).
    public IReadOnlyList<ServiceDependency> ServiceDependencies =>
      [new ServiceDependency.CSharp(typeof(IDbContextFactory<TContext>))];

    // New: checks on the shared resource. Every EFCore binding for the same
    // TContext returns an equal ResourceChecks value, and the engine keeps
    // one copy per (resource, label).
    public IReadOnlyList<ResourceChecks> ResourceChecks => [EFCoreResourceChecks.For<TContext>()];

    // … item-level built-ins (exists, schema-conforms, deserializes) as before …
  }

  public static class EFCoreResourceChecks
  {
    public static ResourceChecks For<TContext>()
      where TContext : DbContext =>
      Resource
        .Of(new ServiceDependency.CSharp(typeof(IDbContextFactory<TContext>)))
        // The resource handle is resolved from DI only if the selected
        // environment uses it, and only when a resource check runs.
        .Using<IDbContextFactory<TContext>>()
        // Resource conditions are async: unlike item checks, they do I/O
        // rather than inspect data that's already loaded.
        .Check(
          condition: async (factory, ct) =>
          {
            await using var db = await factory.CreateDbContextAsync(ct);
            return await db.Database.CanConnectAsync(ct);
          },
          label: "database should be reachable",
          at: CheckAt.PreFlightSample | CheckAt.OnDemand
        )
        .Check(
          condition: async (factory, ct) =>
            (await EFCoreModelDiff.CompareAsync(factory, ct)).IsEmpty,
          label: "database schema should match the EF model",
          at: CheckAt.PreFlightSample | CheckAt.OnDemand
        );
  }
}

// ─────────────────────────────────────────────────────────────────────────────
// 3. Engine behavior
// ─────────────────────────────────────────────────────────────────────────────
//
// - Collection: gather ResourceChecks from the *selected* environment's
//   binding descriptions (they're inspectable data, so this is hermetic),
//   then dedupe by (ServiceDependency, label).
// - Ordering: resource checks run first. They extend the prerequisite chain:
//
//     resource checks ─▶ exists ─▶ schema-conforms ─▶ deserializes ─▶ declared checks
//
//   A failed resource check marks every dependent item's checks Skipped, not
//   Failed, so the report shows one cause instead of eight symptoms.
// - Timing: the same CheckAt flags. Resource checks only make sense at
//   pre-flight and OnDemand, so asking for BeforeWrite/AfterWrite/BeforeRead
//   is an analyzer error in the extension.
// - Severity: the same CheckSeverity, defaulting to Error.
// - Caching: resources have no fingerprint, so resource checks always run
//   unless the extension supplies a `ttl:` (e.g. "schema matches" for 1 hour).
// - FUnit: fixtures replace bindings, so item tests never see resource checks.
//
// The run report groups them by resource:
//
//   Resource SpaceflightsDbContext
//     ✗ database should be reachable                    Error
//       affects 8 items: PreprocessedCompanies, PreprocessedShuttles, ModelInputTable, …
//   Item PreprocessedCompanies
//     – should exist                                    Skipped (resource check failed)
//
// `flowthru catalog list --env Production` lists resources and their checks
// in a section of their own.

// ─────────────────────────────────────────────────────────────────────────────
// 4. Option, not proposed for v1: catalog-declared resource checks
// ─────────────────────────────────────────────────────────────────────────────
//
// A catalog developer might want a check on a resource that no extension
// knows about ("the warehouse should have a `staging` schema"). That would
// need a catalog-level hook, e.g.
//
//   protected override void Resources(ResourceBuilder r) =>
//     r.For<IDbContextFactory<SpaceflightsDbContext>>()
//       .Check(condition: async (f, ct) => …, label: "staging schema should exist");
//
// Left out until someone needs it: it's a second place to declare checks.

#endif
