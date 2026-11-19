namespace SpaceflightsHybridCatalog.Data;

// PROTOTYPE — does not compile. See /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.
//
// The closed set of environments this catalog can run in. Every item whose
// binding differs between environments switches over `Deployment`, and the
// compiler checks that each switch handles every case. Adding a case here
// makes each such switch report the missing case.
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
// On net10 (no unions yet) the same surface is
//   public abstract record Deployment;
//   public sealed record Development : Deployment; …
// and a Flowthru analyzer checks the switches for exhaustiveness instead.

public sealed record Development;
public sealed record Staging;
public sealed record Production;

public union Deployment(Development, Staging, Production);
