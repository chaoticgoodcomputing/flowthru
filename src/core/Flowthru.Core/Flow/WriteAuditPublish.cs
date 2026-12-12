using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Step;

namespace Flowthru.Flow;

/// <summary>
/// The flow rewrite behind write-audit-publish. A step that writes an item
/// with a staging item (<c>.Staged()</c>) writes its staging item instead,
/// and every step that writes staging items is followed by the publish step
/// that publishes them to their items.
/// </summary>
internal static class WriteAuditPublish
{
  /// <summary>
  /// <paramref name="steps"/> with writes to staged items redirected to their
  /// staging items and a publish step after each step that writes staging
  /// items.
  /// </summary>
  /// <exception cref="FlowBuildException">
  /// A step writes a staged item through a view (<c>.InPlace()</c>, a
  /// transfer endpoint), which can't be redirected.
  /// </exception>
  public static IReadOnlyList<IStepNode> Rewrite(IReadOnlyList<IStepNode> steps, string flowLabel)
  {
    var rewritten = new List<IStepNode>(steps.Count);
    foreach (var step in steps)
    {
      var outputs = new List<IItem>(step.Outputs.Count);
      var redirected = false;
      foreach (var output in step.Outputs)
      {
        if (output is IWapItem { StagingItem: { } staging })
        {
          outputs.Add(staging);
          redirected = true;
          continue;
        }
        if (output is not IWapItem && WapItems.Declared(output) is { StagingItem: { } viewed })
          throw new FlowBuildException(
            $"Step '{step.Label}' writes '{output.Label}' through a view, but its item is "
              + $"declared .Staged(), so writes go to its staging item '{viewed.Label}'. Write "
              + $"the staging item's view instead (for example catalog.{output.Label}"
              + ".Staging().InPlace()); Core publishes it after the step."
          );
        outputs.Add(output);
      }
      rewritten.Add(redirected ? new StagedOutputsStep(step, outputs) : step);

      var published = outputs
        .Select(o => o as IWapItem ?? WapItems.Declared(o))
        .Where(w => w?.PublishesTo is not null)
        .Distinct()
        .Select(w => w!.PublishPair())
        .ToList();
      if (published.Count == 0)
        continue;
      var publish = new PublishStep(PublishStep.LabelFor(published), published);
      publish.OnAddedToFlow(flowLabel);
      rewritten.Add(publish);
    }
    return rewritten;
  }
}

/// <summary>
/// A step whose writes to staged items go to their staging items: it
/// reports the staging items as its outputs, so the DAG, caching and
/// pre-flight see what it really writes, and runs the step redirecting
/// (<see cref="StepRun.RedirectingToStaging"/>).
/// </summary>
internal sealed class StagedOutputsStep(IStepNode inner, IReadOnlyList<IItem> outputs) : IStepNode
{
  public string Label => inner.Label;

  public NodeTraits Traits => inner.Traits;

  public FlowIO<ValidationResult> Validate() => inner.Validate();

  public IReadOnlyList<ServiceDependency> ServiceDependencies => inner.ServiceDependencies;

  public string FlowLabel => inner.FlowLabel;

  public void OnAddedToFlow(string flowLabel) => inner.OnAddedToFlow(flowLabel);

  public string? CodeVersion => inner.CodeVersion;

  public Caching.StepUncacheableReason? DeclaredUncacheableReason =>
    inner.DeclaredUncacheableReason;

  public string? DeclaredCacheIdentity => inner.DeclaredCacheIdentity;

  public IReadOnlyList<IItem> Inputs => inner.Inputs;

  public IReadOnlyList<IItem> Outputs { get; } = outputs;

  public string? SourceLanguage => inner.SourceLanguage;

  public FlowIO<FlowUnit> Execute(StepRun run) => inner.Execute(run.RedirectingToStaging());
}
