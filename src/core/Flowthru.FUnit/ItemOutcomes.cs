using System.Text;
using Flowthru.Data.Quality;

namespace Flowthru.Step.Testing;

/// <summary>
/// An item test's declared outcomes didn't match its report. Thrown, rather
/// than raised through a test framework's assertion API, so FUnit works the
/// same under NUnit, xUnit and MSTest.
/// </summary>
public sealed class ItemTestFailedException(string message) : Exception(message);

/// <summary>Checks a report against a test's outcome attributes (ADR 0015).</summary>
internal static class ItemOutcomes
{
  /// <summary>
  /// Every <c>[Fails]</c> label failed and nothing else did; every
  /// <c>[Passes]</c> label ran and passed; every <c>[Skips]</c> label was
  /// skipped. A label that names no check fails the test with the report's
  /// "did you mean …?".
  /// </summary>
  /// <exception cref="ItemTestFailedException">An outcome didn't hold.</exception>
  internal static void Assert(
    string testName,
    ItemReport report,
    IEnumerable<CheckOutcomeAttribute> outcomes
  )
  {
    var problems = new List<string>();
    var expected = outcomes.ToList();
    var resolved = new List<(CheckOutcomeAttribute Outcome, CheckResult Result)>();
    foreach (var outcome in expected)
    {
      try
      {
        resolved.Add((outcome, report[outcome.Label]));
      }
      catch (KeyNotFoundException ex)
      {
        problems.Add($"[{Name(outcome)}] {ex.Message}");
      }
    }

    foreach (
      var label in expected
        .GroupBy(o => o.Label)
        .Where(g => g.Select(o => o.GetType()).Distinct().Count() > 1)
        .Select(g => g.Key)
    )
    {
      problems.Add($"\"{label}\" is declared with more than one outcome.");
    }

    foreach (var (outcome, result) in resolved)
    {
      var held = outcome switch
      {
        FailsAttribute => result.Failed,
        PassesAttribute => result.Passed,
        SkipsAttribute => result.Skipped,
        _ => true,
      };
      if (!held)
        problems.Add(
          $"[{Name(outcome)}] expected \"{result.Label}\" to be {Expected(outcome)}, but it "
            + $"{Describe(result)}."
        );
    }

    var failLabels = expected.OfType<FailsAttribute>().Select(f => f.Label).ToHashSet();
    foreach (var unexpected in report.Failures.Where(r => !failLabels.Contains(r.Label)))
    {
      problems.Add(
        $"\"{unexpected.Label}\" {Describe(unexpected)}, but the test doesn't declare "
          + $"[Fails(label: \"{unexpected.Label}\")]."
      );
    }

    if (problems.Count == 0)
      return;
    var message = new StringBuilder($"{testName}: item '{report.ItemLabel}'");
    foreach (var problem in problems)
      message.Append("\n  - ").Append(problem);
    message.Append("\nOutcomes:");
    foreach (var result in report.Results)
      message.Append($"\n  {result.Outcome, -7} \"{result.Label}\"{Detail(result)}");
    throw new ItemTestFailedException(message.ToString());
  }

  private static string Name(CheckOutcomeAttribute outcome) =>
    outcome.GetType().Name.Replace("Attribute", "", StringComparison.Ordinal);

  private static string Expected(CheckOutcomeAttribute outcome) =>
    outcome switch
    {
      FailsAttribute => "failed",
      PassesAttribute => "passed",
      SkipsAttribute => "skipped",
      _ => "?",
    };

  private static string Describe(CheckResult result) =>
    result.Outcome switch
    {
      CheckOutcome.Passed => "passed",
      CheckOutcome.Failed => $"failed{Detail(result)}",
      CheckOutcome.Skipped => $"was skipped{Detail(result)}",
      _ => result.Outcome.ToString(),
    };

  private static string Detail(CheckResult result) =>
    result.Detail is { Length: > 0 } detail ? $" ({detail})" : "";
}
