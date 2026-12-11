using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>Runs a pre-flight check and hands back its verdict, failing the test if the check itself failed.</summary>
internal static class PreFlightVerdicts
{
  /// <summary>
  /// The verdict <paramref name="check"/> reaches. A check reports what it
  /// finds as <see cref="Validated{TError, TValue}.Invalid"/>; a failed
  /// effect or an exception means the check couldn't run, which fails the
  /// test.
  /// </summary>
  public static async Task<Validated<PreFlightError, FlowUnit>> VerdictOf(
    Func<FlowIO<Validated<PreFlightError, FlowUnit>>> check,
    string what
  )
  {
    FlowIO<Validated<PreFlightError, FlowUnit>> io;
    try
    {
      io = check();
    }
    catch (Exception e)
    {
      Assert.Fail($"{what} threw building its check instead of returning an effect: {e}");
      throw;
    }
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<Validated<PreFlightError, FlowUnit>>.Success>(),
      () => $"{what} failed as an effect instead of reporting a verdict: {result}"
    );
    return ((EffResult<Validated<PreFlightError, FlowUnit>>.Success)result).Value;
  }

  /// <summary>The errors of an invalid verdict; none for a valid one.</summary>
  public static IReadOnlyList<PreFlightError> ErrorsOf(
    Validated<PreFlightError, FlowUnit> verdict
  ) => verdict is Validated<PreFlightError, FlowUnit>.Invalid invalid ? invalid.Errors : [];
}
