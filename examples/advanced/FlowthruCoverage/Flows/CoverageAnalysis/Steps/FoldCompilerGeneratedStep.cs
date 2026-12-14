using Flowthru.Step;
using FlowthruCoverage.Data._02_Intermediate.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// Folds compiler-generated rows into the user-written method that owns them
/// (see <see cref="CompilerGeneratedOwner"/>), so an async method's body, a
/// lambda's body and a local function's body count toward the method they
/// were written in instead of disappearing. Nothing is dropped: every input
/// line is in the output under its owner.
/// </summary>
/// <remarks>
/// <para>
/// The owner's signature comes from the report when it is unambiguous: the
/// class has one user-written method of that name with lines, and its
/// generated members all carry one ordinal. An async or iterator method has no
/// lines of its own (its stub has no sequence points), so with no user-written
/// rows the signature is empty. When overloads make the match ambiguous the
/// generated rows keep the compiler's ordinal (<c>#7</c>) as the signature and
/// form their own method row rather than guessing an overload.
/// </para>
/// <para>
/// A report lists each line of an assembly under one method, so folding
/// doesn't normally put two rows on one line. If it does, they become one
/// line, covered when any of them is.
/// </para>
/// </remarks>
[FlowthruStep]
public static class FoldCompilerGeneratedStep
{
  public static Func<IEnumerable<LineCoverageRow>, IEnumerable<MethodLineRow>> Create()
  {
    return input =>
    {
      var rows = input.Select(r => (Row: r, Owner: CompilerGeneratedOwner.Of(r.ClassName, r.MethodName))).ToList();

      var userSignatures = rows
        .Where(x => !x.Owner.IsGenerated)
        .GroupBy(x => (x.Row.SrcPackage, x.Owner.Class, x.Owner.Method))
        .ToDictionary(g => g.Key, g => g.Select(x => x.Row.MethodSignature).Distinct().ToList());
      var generatedOrdinals = rows
        .Where(x => x.Owner.IsGenerated)
        .GroupBy(x => (x.Row.SrcPackage, x.Owner.Class, x.Owner.Method))
        .ToDictionary(g => g.Key, g => g.Select(x => x.Owner.Ordinal).Distinct().Count());

      string Signature(LineCoverageRow row, CompilerGeneratedOwner.Owner owner)
      {
        if (!owner.IsGenerated)
          return row.MethodSignature;
        var key = (row.SrcPackage, owner.Class, owner.Method);
        var users = userSignatures.GetValueOrDefault(key) ?? [];
        var ordinals = generatedOrdinals[key];
        return (users.Count, ordinals) switch
        {
          (1, <= 1) => users[0],
          (0, 1) => "",
          _ => owner.Ordinal >= 0 ? $"#{owner.Ordinal}" : "#?",
        };
      }

      return rows
        .Select(x => (x.Row, x.Owner, Signature: Signature(x.Row, x.Owner)))
        .GroupBy(x =>
          (
            x.Row.TestProject,
            x.Row.SrcPackage,
            x.Row.RepoPath,
            x.Owner.Class,
            x.Owner.Method,
            x.Signature,
            x.Row.LineNumber
          )
        )
        .Select(g =>
        {
          var first = g.OrderByDescending(x => x.Row.Covered).First();
          var r = first.Row;
          return new MethodLineRow
          {
            RunId = r.RunId,
            CommitSha = r.CommitSha,
            TestProject = r.TestProject,
            EntryKind = r.EntryKind,
            TargetAssembly = r.TargetAssembly,
            SrcPackage = r.SrcPackage,
            IsTargetPackage = r.IsTargetPackage,
            FileOwner = r.FileOwner,
            RepoPath = r.RepoPath,
            OwnerClass = first.Owner.Class,
            OwnerMethod = first.Owner.Method,
            OwnerSignature = first.Signature,
            IsCompilerGenerated = g.All(x => x.Owner.IsGenerated),
            FoldedFromClass = r.ClassName,
            FoldedFromMethod = r.MethodName,
            LineNumber = r.LineNumber,
            Covered = g.Any(x => x.Row.Covered),
            BranchesCovered = g.Max(x => x.Row.BranchesCovered),
            BranchesValid = g.Max(x => x.Row.BranchesValid),
          };
        })
        .ToList();
    };
  }

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="FoldCompilerGeneratedStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static LineCoverageRow Row(string cls, string method, string sig, int line, int hits) =>
      new()
      {
        RunId = "lib",
        CommitSha = "c",
        TestProject = "Pkg.Tests",
        EntryKind = "project",
        TargetAssembly = "Pkg",
        SrcPackage = "Pkg",
        IsTargetPackage = true,
        FileOwner = "Pkg",
        RepoPath = "src/core/Pkg/A.cs",
        ClassName = cls,
        MethodName = method,
        MethodSignature = sig,
        LineNumber = line,
        Covered = hits > 0,
        BranchesCovered = 0,
        BranchesValid = 0,
      };

    private List<MethodLineRow> Fold(params LineCoverageRow[] rows) =>
      Invoke(FoldCompilerGeneratedStep.Create(), rows).ToList();

    [FUnitStepTest(typeof(FoldCompilerGeneratedStep))]
    public void AsyncBody_IsAttributedToTheMethodByName()
    {
      var result = Fold(
        Row("Ns.Cli/<CleanAsync>d__7", "MoveNext", "()", 10, 1),
        Row("Ns.Cli/<CleanAsync>d__7", "MoveNext", "()", 11, 0)
      );

      Assert.That(result.Select(r => (r.OwnerClass, r.OwnerMethod, r.OwnerSignature)).Distinct(),
        Is.EqualTo(new[] { ("Ns.Cli", "CleanAsync", "") }));
      Assert.That(result.All(r => r.IsCompilerGenerated));
      Assert.That(result.Count(r => r.Covered), Is.EqualTo(1));
    }

    [FUnitStepTest(typeof(FoldCompilerGeneratedStep))]
    public void Lambda_JoinsItsMethod_AndSharedLinesMerge()
    {
      var result = Fold(
        Row("Ns.A", "Run", "(System.Int32)", 5, 0),
        Row("Ns.A", "Run", "(System.Int32)", 6, 0),
        Row("Ns.A/<>c", "<Run>b__3_0", "(System.String)", 6, 4),
        Row("Ns.A/<>c", "<Run>b__3_0", "(System.String)", 7, 2)
      );

      Assert.That(result.Select(r => (r.OwnerMethod, r.OwnerSignature)).Distinct(),
        Is.EqualTo(new[] { ("Run", "(System.Int32)") }));
      Assert.That(result.Select(r => r.LineNumber), Is.EquivalentTo(new[] { 5, 6, 7 }));
      Assert.That(result.Single(r => r.LineNumber == 6).Covered, Is.True);
      Assert.That(result.Single(r => r.LineNumber == 6).IsCompilerGenerated, Is.False);
    }

    [FUnitStepTest(typeof(FoldCompilerGeneratedStep))]
    public void AmbiguousOverloads_KeepTheOrdinal()
    {
      var result = Fold(
        Row("Ns.A/<Load>d__2", "MoveNext", "()", 5, 1),
        Row("Ns.A/<Load>d__3", "MoveNext", "()", 9, 1)
      );

      Assert.That(result.Select(r => r.OwnerSignature), Is.EquivalentTo(new[] { "#2", "#3" }));
    }

    [FUnitStepTest(typeof(FoldCompilerGeneratedStep))]
    public void UserWrittenRows_PassThrough()
    {
      var row = Fold(Row("Ns.A", "Get", "()", 3, 1)).Single();

      Assert.That((row.OwnerClass, row.OwnerMethod, row.OwnerSignature, row.IsCompilerGenerated),
        Is.EqualTo(("Ns.A", "Get", "()", false)));
    }
  }
#endif
}
