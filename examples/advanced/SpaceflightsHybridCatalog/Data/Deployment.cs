using Flowthru.Data.Catalog;

namespace SpaceflightsHybridCatalog.Data;

// PROTOTYPE — does not compile. See /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.
//
// The closed set of environments this catalog can run in. Every item whose
// binding differs between environments switches over `Deployment`, and the
// build checks that each switch handles every case. Adding a case makes each
// such switch report the missing case.
//
// This is the net10 shape: an abstract record with a private constructor and
// nested sealed cases. Two analyzers make it behave like a C# union:
//   - FT0001 (widened to user environment types) reports a missing case as an
//     error, even if the switch has a `_` arm.
//   - A DiagnosticSuppressor removes CS8509 ("not exhaustive") from switches
//     that handle every case. Without it, C# warns on every complete switch,
//     because it can't know the record hierarchy is closed.
// Both were verified in the compile spike (see PROTOTYPE.md). When the repo
// moves to .NET 11, this becomes
//   public union Deployment(Development, Staging, Production);
// and the analyzers retire.
//
// Catalog partials that switch over it add
//   using static SpaceflightsHybridCatalog.Data.Deployment;
// so arms read `Development =>` rather than `Deployment.Development =>`.
//
// Cases are plain names. They deliberately carry no dependencies (no
// DbContextFactory, no paths). Binding arms return a *description* of the
// binding (store kind, location, context type), and Flowthru resolves
// dependencies from that description for the selected environment only. That
// keeps every arm of every switch evaluable without DI, so pre-flight,
// `flowthru catalog list --env <name>`, and metadata export can show where
// each item lives in each environment without connecting to anything.
//
// The case type's name is the environment name: `--env Staging` (or
// DOTNET_ENVIRONMENT=Staging) selects `Staging`. A name that matches no case
// fails hermetic pre-flight.
//
// IClosedEnvironment marks it as an environment type: only anchors over one
// offer the two-argument Bind, so a single-environment catalog can't call it.

public abstract record Deployment : IClosedEnvironment
{
  private Deployment() { }

  public sealed record Development : Deployment;

  public sealed record Staging : Deployment;

  public sealed record Production : Deployment;
}
