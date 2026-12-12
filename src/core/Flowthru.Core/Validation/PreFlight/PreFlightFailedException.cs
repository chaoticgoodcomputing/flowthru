namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The registered flows fail pre-flight before anything can run: an unknown
/// environment (FT3012), an item that can't be bound (FT3011), or a merged
/// DAG that's structurally invalid. Thrown by the host's commands that return
/// a report rather than a <c>FlowResult</c> (<c>ResolveCheckTimings</c>,
/// <c>CheckAsync</c>); a run returns the same errors as values.
/// </summary>
/// <remarks>
/// <see cref="Errors"/> keeps each error's diagnostic code, so a caller can
/// print them the way a run does (<see cref="Diagnostics.ConsoleErrorFormatter.FormatAll"/>).
/// It stays an <see cref="InvalidOperationException"/> for callers that catch that.
/// </remarks>
public sealed class PreFlightFailedException : InvalidOperationException
{
  /// <summary>Wrap <paramref name="errors"/>.</summary>
  public PreFlightFailedException(IReadOnlyList<PreFlightError> errors)
    : base(
      "The registered flows fail pre-flight: "
        + string.Join(
          "; ",
          (errors ?? throw new ArgumentNullException(nameof(errors))).Select(e => e.Message)
        )
    )
  {
    Errors = errors;
  }

  /// <summary>Every pre-flight error, in the order found.</summary>
  public IReadOnlyList<PreFlightError> Errors { get; }
}
