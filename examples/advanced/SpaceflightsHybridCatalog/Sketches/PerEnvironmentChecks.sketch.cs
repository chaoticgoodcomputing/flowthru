// SKETCH — open question 21 (should checks vary by environment?).
// Illustration only; never compiled. See /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.
//
// DECIDED: option A, never. Checks, including their severity, are identical in
// every environment. Cases like the volume check below are handled by testing
// with generated bulk data (FUnit's `Samples.Generate(n, …)`, question 2), not
// by weakening the check where the data is small. Kept as a record of the
// options considered.
#if FLOWTHRU_PROTOTYPE_ILLUSTRATION

// The motivating case: a volume check that's right for Production and wrong
// for Development, whose data is a small local sample.
//
//   .Check(
//     condition: r => r.RowCount().MustBeGreaterThan(5000),
//     label: "should have production-scale volume"
//   )
//
// The decision so far is to keep *conditions* identical everywhere; at most,
// an environment may change a check's severity or switch it off. Below are
// three ways to express that, then what each costs. Option A ("never") is the
// current lean and needs no code at all.

// ─────────────────────────────────────────────────────────────────────────────
// Option B: per-check severity as an environment switch
// ─────────────────────────────────────────────────────────────────────────────

public partial class Catalog
{
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        .Check(
          condition: r => r.RowCount().MustBeGreaterThan(5000),
          label: "should have production-scale volume",
          // An overload of `severity:` takes Func<TEnv, CheckSeverity>.
          // Exhaustive like Bind: adding an environment forces a decision.
          // `CheckSeverity.Off` would be a new level, needed for "disable".
          severity: env =>
            env switch
            {
              Development => CheckSeverity.Off,
              Staging => CheckSeverity.Warn,
              Production => CheckSeverity.Error,
            }
        )
        .Bind( /* … */
        )
    );
}

// Costs:
//   + Visible in code, next to the check, and checked for exhaustiveness.
//   − Every check signature gains a TEnv-dependent overload, which only
//     exists on CatalogAbstract<TEnv>. Single-environment catalogs can't use it.
//   − Invites gradual drift: once severity can switch, "just this once" a
//     condition will want to switch too.

// ─────────────────────────────────────────────────────────────────────────────
// Option C: one policy per environment, no per-check change
// ─────────────────────────────────────────────────────────────────────────────

public static class ProgramSketchC
{
  public static void Register(IFlowthruBuilder flowthru, string environment) =>
    flowthru
      .RegisterCatalog<Catalog>()
      .SelectEnvironment(environment)
      // Applies to every check in the selected environment.
      .WithCheckPolicy(env =>
        env switch
        {
          Development => CheckPolicy.DowngradeErrorsTo(CheckSeverity.Warn),
          Staging or Production => CheckPolicy.AsDeclared,
        }
      );
}

// Costs:
//   + No change to the check API at all.
//   + Matches how teams usually think: "Development is advisory".
//   − Blunt: it can't say "only the volume check is advisory in Development".
//   − Downgrading *every* error in Development hides real bugs locally, which
//     undercuts the point of environment-agnostic checks.

// ─────────────────────────────────────────────────────────────────────────────
// Option D: severity overrides in configuration
// ─────────────────────────────────────────────────────────────────────────────
//
// Reuses the configuration-override convention already decided for binding
// values (question 12), keyed by item label and check id:
//
//   appsettings.Development.json
//   {
//     "Flowthru": {
//       "Catalog": {
//         "ModelInputTable": {
//           "Checks": {
//             "should-have-production-scale-volume": { "Severity": "Off" }
//           }
//         }
//       }
//     }
//   }
//
// Costs:
//   + No change to the check API or catalog code.
//   + Ops-tunable without a rebuild, consistent with binding-value overrides.
//   − Invisible when reading the catalog; `flowthru catalog list --env` has to
//     show the effective severity, or it becomes a hidden switch.
//   − Keys off the check id, so it breaks silently when a label is reworded,
//     unless the check pins `id:` (question 24). An override that matches no
//     check should fail hermetic pre-flight.
//   − Can only change severity (including Off), never the condition: that
//     limit is the point.

// ─────────────────────────────────────────────────────────────────────────────
// Summary
// ─────────────────────────────────────────────────────────────────────────────
//
//                       code change   granularity   visible in catalog   needs TEnv
//   A  never            none          —             —                    no
//   B  severity switch  per check     per check     yes                  yes
//   C  env policy       registration  whole env     no                   yes
//   D  config override  none          per check     via catalog list     no

#endif
