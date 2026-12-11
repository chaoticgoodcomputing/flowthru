using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Diagnostics;

/// <summary>
/// What the metadata provider kits share: a scratch directory per law for
/// the provider's artifacts, and the flows and runs the laws describe.
/// </summary>
public abstract class MetadataProviderKit
{
  private string? _scratch;

  /// <summary>
  /// A directory of the current law's own, removed after it: a provider that
  /// writes artifacts writes them here.
  /// </summary>
  protected string Scratch =>
    _scratch ??= Directory
      .CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"flowthru-metadata-kit-{Guid.NewGuid():N}")
      )
      .FullName;

  [TearDown]
  public void RemoveScratch()
  {
    if (_scratch is not null && Directory.Exists(_scratch))
      Directory.Delete(_scratch, recursive: true);
    _scratch = null;
  }

  /// <summary>Whether anything has been written under <see cref="Scratch"/>.</summary>
  protected bool ScratchHoldsAnything =>
    _scratch is not null
    && Directory.Exists(_scratch)
    && Directory.EnumerateFileSystemEntries(_scratch).Any();

  /// <summary>
  /// A three-step flow: <c>load</c> → <c>clean</c> → <c>report</c>, over
  /// in-memory items.
  /// </summary>
  protected static BuiltFlow SampleFlow() => Sample(onlyClean: false);

  /// <summary>The whole sample flow, unsliced.</summary>
  protected static FlowMetadataContext Unsliced() => FlowMetadataContext.Unsliced(SampleFlow());

  /// <summary>A flow with no steps.</summary>
  protected static FlowMetadataContext EmptyFlow() =>
    FlowMetadataContext.Unsliced(FlowBuilder.CreateFlow("empty", _ => { }));

  /// <summary>The sample flow sliced to <c>clean</c> under the flow label <c>cleaning</c>.</summary>
  protected static FlowMetadataContext Sliced() =>
    new()
    {
      MergedFlow = SampleFlow(),
      EffectiveFlow = Sample(onlyClean: true),
      ActiveStepLabels = new HashSet<string>(["clean"], StringComparer.Ordinal),
      RequestedFlowLabel = "cleaning",
    };

  private static BuiltFlow Sample(bool onlyClean)
  {
    var raw = ItemFactory.Singleton.Memory<int>("raw");
    var loaded = ItemFactory.Singleton.Memory<int>("loaded");
    var cleaned = ItemFactory.Singleton.Memory<int>("cleaned");
    var reported = ItemFactory.Singleton.Memory<int>("reported");
    return onlyClean
      ? FlowBuilder.CreateFlow(
        "cleaning",
        p => p.AddStep<int, int>("clean", x => x + 1, loaded, cleaned)
      )
      : FlowBuilder.CreateFlow(
        "sample",
        p =>
          p.AddStep<int, int>("load", x => x, raw, loaded)
            .AddStep<int, int>("clean", x => x + 1, loaded, cleaned)
            .AddStep<int, int>("report", x => x * 2, cleaned, reported)
      );
  }

  /// <summary>The runs the post-run laws report on, by name.</summary>
  protected static IEnumerable<TestCaseData> Runs()
  {
    yield return Run(
      "a successful run",
      Succeeded("load"),
      Succeeded("clean"),
      Succeeded("report")
    );
    yield return Run(
      "a failed run",
      Succeeded("load"),
      new StepResult.Failed(
        "clean",
        new RuntimeError.External(
          "step:clean",
          new InvalidOperationException("the kit's step failed")
        ),
        TimeSpan.FromMilliseconds(3)
      ),
      new StepResult.Skipped("report", "Earlier step failed under StopOnFirstError")
    );
    yield return Run(
      "a dry run",
      new StepResult.Skipped("load", "Dry run"),
      new StepResult.Skipped("clean", "Dry run"),
      new StepResult.Skipped("report", "Dry run")
    );
    yield return new TestCaseData(
      new FlowResult(
        [
          new StepResult.Failed(
            "preflight:registration:kit-hook",
            new RuntimeError.PreFlightFailed(
              new PreFlightError.RegistrationCheckFailed("kit-hook", "the kit's hook failed")
            ),
            TimeSpan.Zero
          ),
        ]
      )
      {
        PreFlightFailed = true,
      }
    ).SetArgDisplayNames("a run refused before it started");
    yield return new TestCaseData(new FlowResult([])).SetArgDisplayNames("a run of nothing");
  }

  private static TestCaseData Run(string name, params StepResult[] results) =>
    new TestCaseData(new FlowResult(results, TimeSpan.FromMilliseconds(10))).SetArgDisplayNames(
      name
    );

  private static StepResult Succeeded(string label) =>
    new StepResult.Succeeded(label, TimeSpan.FromMilliseconds(2));
}
