namespace Flowthru.Data.Quality;

/// <summary>
/// An item that carries declared checks. Pre-flight uses it to run an input
/// item's checks against what is stored, without knowing the item's type.
/// </summary>
internal interface ICheckedItem
{
  /// <summary>The item's catalog label.</summary>
  string Label { get; }

  /// <summary>True when the item declares at least one check.</summary>
  bool HasChecks { get; }

  /// <summary>True when the item declares at least one observation.</summary>
  bool HasObservations { get; }

  /// <summary>
  /// Load the stored value and evaluate every check against it. Failed
  /// <see cref="CheckSeverity.Warn"/> checks are logged; deciding what an
  /// <see cref="CheckSeverity.Error"/> failure stops is the caller's job.
  /// </summary>
  FlowIO<ItemReport> RunChecks();

  /// <summary>
  /// A report of every declared check marked <see cref="CheckOutcome.Skipped"/>
  /// with <paramref name="detail"/>, without loading anything: what pre-flight
  /// reports when a prerequisite of the declared checks failed.
  /// </summary>
  ItemReport SkipChecks(string detail);

  /// <summary>
  /// <c>true</c> when some check runs at one of <paramref name="timings"/> on
  /// this item as an input the run doesn't write.
  /// </summary>
  bool HasChecksAt(CheckAt timings);

  /// <summary>
  /// Load the stored value and evaluate the checks that run at one of
  /// <paramref name="timings"/> for this item's role in the run:
  /// <paramref name="writtenByRun"/> when a step of the flow writes it. With
  /// <paramref name="sampleRows"/>, only the first rows are judged. With a
  /// check cache in <paramref name="run"/>, a check whose pass was recorded
  /// against the stored fingerprint isn't re-run, and the observations computed
  /// land in the run's log.
  /// </summary>
  FlowIO<ItemReport> RunStoredChecks(
    CheckAt timings,
    bool writtenByRun,
    Flow.RunState run,
    int? sampleRows = null
  );

  /// <summary>
  /// <see cref="SkipChecks"/>, for only the checks that run at one of
  /// <paramref name="timings"/>.
  /// </summary>
  ItemReport SkipChecksAt(CheckAt timings, string detail);

  /// <summary>
  /// Each declared check's and observation's row of the checks × timings matrix, for
  /// this item in the selected environment, given whether the flows write it.
  /// </summary>
  IReadOnlyList<CheckTimingRow> ResolveTimings(bool writtenByRun);
}
