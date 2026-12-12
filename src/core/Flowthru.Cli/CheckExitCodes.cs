using Flowthru.Data.Quality;

namespace Flowthru.Cli;

/// <summary>
/// The exit codes of <c>flowthru check</c>, for cron and CI. <c>0</c> to
/// <see cref="MaxMarked"/>: the number of checked items marked invalid when
/// the check finished. <see cref="CouldNotCheck"/>: the check couldn't judge
/// everything it was asked to, so no count is given.
/// </summary>
public static class CheckExitCodes
{
  /// <summary>
  /// The most marked items the exit code reports; more still exit with this.
  /// Exit codes wrap at 256, and the shell reserves 126 and above for a
  /// command it couldn't run or a signal that killed it.
  /// </summary>
  public const int MaxMarked = 125;

  /// <summary>
  /// The check couldn't judge everything it was asked to: a bad argument, an
  /// unknown <c>--item</c>, flows that don't build, recorded state a run
  /// would refuse, a state lock it couldn't take or lost, or an item whose
  /// stored data couldn't be loaded. It wins over a count, which would
  /// undercount. An Error resource check that failed is counted, not this: it
  /// marks the items a step writes through the resource.
  /// </summary>
  public const int CouldNotCheck = 255;

  /// <summary>
  /// The exit code for <paramref name="report"/>: <see cref="CouldNotCheck"/>
  /// when it is <see cref="OnDemandReport.Incomplete"/> or names an unknown
  /// item, otherwise the number of its <see cref="OnDemandReport.InvalidItems"/>,
  /// capped at <see cref="MaxMarked"/>.
  /// </summary>
  public static int For(OnDemandReport report)
  {
    ArgumentNullException.ThrowIfNull(report);
    if (report.Incomplete || report.UnknownItems.Count > 0)
      return CouldNotCheck;
    return Math.Min(report.InvalidItems.Count, MaxMarked);
  }
}
