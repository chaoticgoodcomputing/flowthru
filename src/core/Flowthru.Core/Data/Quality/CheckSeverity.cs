namespace Flowthru.Data.Quality;

/// <summary>
/// What a failed check does (ADR 0012). Checks never vary by environment,
/// severity included.
/// </summary>
public enum CheckSeverity
{
  /// <summary>
  /// The default. A failure stops what the check guards: the run, when an
  /// input fails at pre-flight; the step, when an output fails before write
  /// (nothing is written).
  /// </summary>
  Error = 0,

  /// <summary>A failure is reported and the run continues.</summary>
  Warn = 1,

  /// <summary>A failure is evaluated and recorded, but never surfaced as a problem.</summary>
  Info = 2,
}
