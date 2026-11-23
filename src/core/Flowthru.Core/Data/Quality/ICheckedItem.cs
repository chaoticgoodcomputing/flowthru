namespace Flowthru.Data.Quality;

/// <summary>
/// An item that carries declared checks. Pre-flight uses it to run an input
/// item's checks against what is stored, without knowing the item's type.
/// </summary>
public interface ICheckedItem
{
  /// <summary>The item's catalog label.</summary>
  string Label { get; }

  /// <summary>True when the item declares at least one check.</summary>
  bool HasChecks { get; }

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
}
