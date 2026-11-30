using Flowthru.Data.Storage;

namespace Flowthru.Data.Quality;

/// <summary>
/// The labels of the checks every item reports without declaring them
/// (ADR 0012). They are reported and asserted like declared checks:
/// <c>report[label: BuiltinChecks.ShouldConformToSchema]</c>.
/// </summary>
/// <remarks>
/// At pre-flight the checks form a prerequisite chain: resource checks, then
/// <see cref="ShouldExist"/>, then <see cref="ShouldConformToSchema"/>, then
/// <see cref="EveryRowShouldDeserialize"/>, then the declared checks. A failed
/// link marks every later check <see cref="CheckOutcome.Skipped"/>.
/// </remarks>
public static class BuiltinChecks
{
  /// <summary>The stored data is there to read.</summary>
  public const string ShouldExist = "should exist";

  /// <summary>The stored data has the fields and format the item's schema declares.</summary>
  public const string ShouldConformToSchema = "should conform to the schema";

  /// <summary>Every stored row reads into the item's row type.</summary>
  public const string EveryRowShouldDeserialize = "every row should deserialize";

  /// <summary>The item's storage can be written to.</summary>
  public const string WriteTargetShouldBeReachable = "write target should be reachable";

  /// <summary>Every built-in check's label, in chain order.</summary>
  internal static IReadOnlyList<string> All { get; } =
    [ShouldExist, ShouldConformToSchema, EveryRowShouldDeserialize, WriteTargetShouldBeReachable];

  /// <summary>
  /// The built-in checks that run at <paramref name="level"/>, in chain order:
  /// shallow runs exists and conforms, deep adds deserializes, and target runs
  /// write-target reachability alone. <see cref="InspectionLevel.None"/> runs none.
  /// </summary>
  internal static IReadOnlyList<string> At(InspectionLevel level) =>
    level switch
    {
      InspectionLevel.None => [],
      InspectionLevel.Shallow => [ShouldExist, ShouldConformToSchema],
      InspectionLevel.Deep => [ShouldExist, ShouldConformToSchema, EveryRowShouldDeserialize],
      InspectionLevel.Target => [WriteTargetShouldBeReachable],
      _ => throw new ArgumentOutOfRangeException(nameof(level), level, null),
    };

  /// <summary>
  /// Which built-in check a probe error at <paramref name="level"/> belongs
  /// to. Bindings contribute the built-in checks as
  /// <see cref="StructuralChecks{T}"/>, answered by the adapter's probes
  /// (<c>ProbeSample</c>, <c>ProbeAllRows</c>, <c>ProbeWriteTarget</c>).
  /// </summary>
  internal static string Classify(ValidationErrorType error, InspectionLevel level) =>
    (level, error) switch
    {
      (InspectionLevel.Target, _) => WriteTargetShouldBeReachable,
      (_, ValidationErrorType.NotFound) => ShouldExist,
      (InspectionLevel.Shallow, _) => ShouldConformToSchema,
      (
        _,
        ValidationErrorType.SchemaMismatch
          or ValidationErrorType.TypeMismatch
          or ValidationErrorType.InvalidFormat
          or ValidationErrorType.EmptyDataset
      ) => ShouldConformToSchema,
      _ => EveryRowShouldDeserialize,
    };

  /// <summary>
  /// The built-in checks at <paramref name="level"/> as results of
  /// <paramref name="inspection"/>, in chain order, with every check after the
  /// first failure skipped. <paramref name="failed"/> is that failure, or
  /// <c>null</c> when every built-in check passed.
  /// </summary>
  internal static IReadOnlyList<CheckResult> FromInspection(
    ValidationResult inspection,
    InspectionLevel level,
    out CheckResult? failed
  )
  {
    failed = null;
    var results = new List<CheckResult>();
    foreach (var label in At(level))
    {
      if (failed is not null)
      {
        results.Add(Prerequisites.Skip(Result(label, CheckOutcome.Skipped, null), failed));
        continue;
      }
      var errors = inspection.Errors.Where(e => Classify(e.ErrorType, level) == label).ToArray();
      var result =
        errors.Length == 0
          ? Result(label, CheckOutcome.Passed, null)
          : Result(label, CheckOutcome.Failed, string.Join("; ", errors.Select(e => e.Message)));
      if (result.Failed)
        failed = result;
      results.Add(result);
    }
    return results;
  }

  /// <summary>
  /// The built-in checks at <paramref name="level"/>, every one skipped
  /// because <paramref name="prerequisite"/> (a resource check) failed.
  /// </summary>
  internal static IReadOnlyList<CheckResult> SkippedAt(
    InspectionLevel level,
    CheckResult prerequisite
  ) =>
    At(level)
      .Select(label => Prerequisites.Skip(Result(label, CheckOutcome.Skipped, null), prerequisite))
      .ToArray();

  private static CheckResult Result(string label, CheckOutcome outcome, string? detail) =>
    new(
      CheckIds.FromLabel(label),
      label,
      CheckSeverity.Error,
      outcome,
      detail,
      ConditionSource: string.Empty,
      OffendingValues: []
    );
}

/// <summary>The prerequisite chain's skip rule.</summary>
internal static class Prerequisites
{
  /// <summary>
  /// <paramref name="check"/> marked <see cref="CheckOutcome.Skipped"/>
  /// because <paramref name="prerequisite"/> failed.
  /// </summary>
  internal static CheckResult Skip(CheckResult check, CheckResult prerequisite) =>
    check with
    {
      Outcome = CheckOutcome.Skipped,
      Detail = Because(prerequisite.Label),
      OffendingValues = [],
    };

  /// <summary>The detail a skipped check reports.</summary>
  internal static string Because(string failedLabel) => $"skipped: \"{failedLabel}\" failed";

  /// <summary>
  /// True when a failure of <paramref name="result"/> should skip the checks
  /// after it. Only <see cref="CheckSeverity.Error"/> failures do: a
  /// <see cref="CheckSeverity.Warn"/> failure lets the run continue, so the
  /// later checks still have something to judge.
  /// </summary>
  internal static bool Blocks(CheckResult result) =>
    result.Failed && result.Severity == CheckSeverity.Error;
}
