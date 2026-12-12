---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core/Flow/ParallelFlowScheduler.cs
  - /src/core/Flowthru.Core/Validation/Runtime/RuntimeError.cs
  - /tests/helpers/Flowthru.Tests.Kits/Flow/IFlowSchedulerLaws.cs
---

# A failed step fails only the steps that depend on it

A run stopped at its first failed step unless `--continue-on-error` was passed, so one broken branch hid every other branch's outcome. Without the flag, a step downstream of a failure was reported Skipped, the same outcome a dry run gives, so a run's report couldn't say what the failure cost.

## Decided

- **A failure fails its dependents.** Every step that depends on a failed step, directly or through other steps, fails without running, with `RuntimeError.UpstreamFailed` (FT4008) naming the failed steps that stopped it, not the dependents in between. A failed step produced nothing, so its dependents' inputs hold whatever an earlier run left there.
- **The rest of the flow runs.** Steps that don't depend on a failure run to completion, so one run reports every independent failure.
- **`StopOnFirstError` keeps its meaning, off by default.** With it (CLI `--stop-on-first-error`), no step starts after the first failure; steps already running finish. The failure's dependents still fail with FT4008, and every other step that didn't start is Skipped, naming the failure. `--continue-on-error` is gone: it is the default.
- **Skipped means the step was never due to run**: a dry run, or a run stopped by `StopOnFirstError`. A cached step is Succeeded with reason `cached`.
- **Every scheduler keeps this.** `IFlowSchedulerLaws` holds the semantics, so an alternative `IFlowScheduler` reports the same outcomes.
- **Reports keep it visible.** Run metadata gives an upstream failure status `failed` with `failedUpstream`, no duration and `cache.ran` false; Mermaid labels it `(failed upstream)` in the skipped colour, since it never ran.

### Amendment (2026-12-11): why `StopOnFirstError` is off by default

`ExecutionOptions.StopOnFirstError` defaults to `false` because a failure already stops every step it can harm: each step that depends on the failed step, directly or not, fails with FT4008 without running, so none of them reads an output the failure left stale. Stopping at the first failure would also halt the independent branches, which don't read anything the failure touched. They run on, so one run reports every independent failure instead of one per rerun. The option stays for a run that should end at its first failure.

## Considered options

- **Keep dependents Skipped.** Rejected: a skipped step reads as harmless, and a run that left half its outputs unbuilt looked partly fine.
- **Keep fail-fast as the default.** Rejected: a data run is long, and stopping unrelated branches at the first failure costs a rerun to find the next one. Fail-fast stays one flag away.
- **Name only the direct upstream step.** Rejected: in a long chain the direct producer failed only because its own producer did; the root cause is what to fix.

## Consequences

- **Flow Developer:** a failed run reports the failing step and, for each step it stopped, FT4008 naming it. Fix the named step. Pass `--stop-on-first-error` for the old stop-at-first-failure run.
- **Core Developer:** `RuntimeError` has the `UpstreamFailed` case; an exhaustive switch over it needs the arm. `FlowResult.FirstFailure` is still a step that failed on its own, because a dependent comes after its producer in a flow's order.
- **Extension Developer:** a scheduler runs `IFlowSchedulerLaws`, which now asserts the dependents' failures and the independent branches' completion.
