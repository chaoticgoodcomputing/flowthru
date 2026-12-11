---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core.CodeFixes/Ft1006RemoveConflictingDefinitionFix.cs
  - /src/core/Flowthru.FUnit.CodeFixes/Fu201ScaffoldFailingTestFix.cs
  - /tests/helpers/Flowthru.Tests.Helpers/FixAllScopeAssertions.cs
---

# Code migrations ship as code fixes that Fix All across a solution

A release that breaks user code (a renamed API, a stricter analyzer) needs a way to move a whole codebase forward. Flowthru doesn't ship a separate rewriting tool for that. Every diagnostic already ships with a code fix, so the fixes are the migration: `dotnet format analyzers --diagnostics FTxxxx` applies them across a solution from the command line.

## Decided

- **Code migrations are code fixes, applied with `dotnet format analyzers --diagnostics`.** The upgrade guide names the diagnostics to run. Data migrations (stored files such as the cache manifest) are a separate mechanism.
- **Every code fix supports Fix All at solution scope.** `dotnet format` applies only fixes whose `GetFixAllProvider()` returns a provider whose supported scopes include `FixAllScope.Solution`. A fix that returns `null` is silently skipped.
- **A fix uses `WellKnownFixAllProviders.BatchFixer` when its edits are independent and stay in the diagnostic's document.** Otherwise it supplies its own provider that plans every diagnostic in scope and applies them together:
  - a fix that edits another document (FU201 adds a test to the item's test class, which may sit in another file) groups its edits by target;
  - a fix that keeps one of several sites (FT1006 removes all but one conflicting `Definition`) picks the same site in every scope: the one that applying the fix site by site would leave.
- **A test enforces the rule** for every `CodeFixProvider` in `Flowthru.Core.CodeFixes` and `Flowthru.FUnit.CodeFixes`: `FixAllScopeTests` in each code-fix test project, because the architecture tests don't reference Roslyn.

## Considered options

- **A `flowthru migrate` command that rewrites code.** Rejected: it would duplicate what the code fixes already do, and `dotnet format` already runs fixes across a solution.
- **Allowing per-site-only fixes (`GetFixAllProvider() => null`).** Rejected: such a fix is invisible to `dotnet format`, so its diagnostic can't be part of a migration.

## Consequences

- A new code fix needs a Fix All test when it doesn't use the batch fixer.
- Fix All for a "keep one of several" fix must be deterministic across scopes, or a migration's result depends on how it was invoked.
