using Flowthru.Step;
using FlowthruCoverage.Catalogs._02_Intermediate.Schemas;
#if FUNIT_ENABLED
using Flowthru.Data.Storage;
using Flowthru.Step.Testing;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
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
/// class has one user-written method of that name with lines, no method of
/// that name without lines, and its generated members all carry one ordinal.
/// An async or iterator method has no lines of its own (its stub has no
/// sequence points), so with no user-written rows the signature is empty. When
/// overloads make the match ambiguous the generated rows keep the compiler's
/// ordinal (<c>#7</c>) as the signature and form their own method row rather
/// than guessing an overload.
/// </para>
/// <para>
/// A report doesn't list a method without lines, so the only evidence of one is
/// its state machine: <c>&lt;M&gt;d__7</c> is generated for an async or iterator
/// method <c>M</c>, whose stub has no lines, so a method <c>M</c> with lines is
/// never its owner. Rows carrying a state machine's ordinal (the state machine
/// and the lambdas and local functions of the same method) belong to that
/// line-less method: beside a method of that name with lines they keep the
/// ordinal, so a sync overload and an async overload stay two methods.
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
      var rows = input
        .Select(r => (Row: r, Owner: CompilerGeneratedOwner.Of(r.ClassName, r.MethodName)))
        .ToList();

      var userSignatures = rows.Where(x => !x.Owner.IsGenerated)
        .GroupBy(x => (x.Row.SrcPackage, x.Owner.Class, x.Owner.Method))
        .ToDictionary(g => g.Key, g => g.Select(x => x.Row.MethodSignature).Distinct().ToList());
      var generatedOrdinals = rows.Where(x => x.Owner.IsGenerated)
        .GroupBy(x => (x.Row.SrcPackage, x.Owner.Class, x.Owner.Method))
        .ToDictionary(g => g.Key, g => g.Select(x => x.Owner.Ordinal).Distinct().ToList());
      // Ordinals of methods known to have no lines: async and iterator methods,
      // named by their state machines.
      var lineless = rows.Where(x =>
          x.Owner.IsGenerated && IsStateMachineOf(x.Row.ClassName, x.Owner.Method)
        )
        .GroupBy(x => (x.Row.SrcPackage, x.Owner.Class, x.Owner.Method))
        .ToDictionary(g => g.Key, g => g.Select(x => x.Owner.Ordinal).ToHashSet());

      string Signature(LineCoverageRow row, CompilerGeneratedOwner.Owner owner)
      {
        if (!owner.IsGenerated)
          return row.MethodSignature;
        var key = (row.SrcPackage, owner.Class, owner.Method);
        var users = userSignatures.GetValueOrDefault(key) ?? [];
        var ordinals = generatedOrdinals[key];
        var withoutLines = lineless.GetValueOrDefault(key) ?? [];
        var ordinal = owner.Ordinal >= 0 ? $"#{owner.Ordinal}" : "#?";
        if (withoutLines.Contains(owner.Ordinal))
          return users.Count == 0 && ordinals.Count == 1 ? "" : ordinal;
        return (users.Count, ordinals.Count(o => !withoutLines.Contains(o))) switch
        {
          (1, <= 1) => users[0],
          (0, 1) when ordinals.Count == 1 => "",
          _ => ordinal,
        };
      }

      return rows.Select(x => (x.Row, x.Owner, Signature: Signature(x.Row, x.Owner)))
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

  /// <summary>
  /// Whether Cobertura class <paramref name="className"/> is the state machine
  /// of an async or iterator method named <paramref name="method"/> itself
  /// (<c>Outer/&lt;M&gt;d__7</c>), not of a lambda or local function in it.
  /// </summary>
  private static bool IsStateMachineOf(string className, string method) =>
    className.Split('/').Any(s => s.StartsWith($"<{method}>d__", StringComparison.Ordinal));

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

      Assert.That(
        result.Select(r => (r.OwnerClass, r.OwnerMethod, r.OwnerSignature)).Distinct(),
        Is.EqualTo(new[] { ("Ns.Cli", "CleanAsync", "") })
      );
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

      Assert.That(
        result.Select(r => (r.OwnerMethod, r.OwnerSignature)).Distinct(),
        Is.EqualTo(new[] { ("Run", "(System.Int32)") })
      );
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

    /// <summary>
    /// A sync overload with lines beside an async overload, whose stub has no
    /// lines: the async body (and a lambda in it) keeps the state machine's
    /// ordinal instead of joining the sync overload, while a lambda in the sync
    /// overload still joins it.
    /// </summary>
    [FUnitStepTest(typeof(FoldCompilerGeneratedStep))]
    public void AsyncOverload_BesideASyncOverload_StaysItsOwnMethod()
    {
      var result = Fold(
        Row("Ns.A", "Load", "(System.Int32)", 3, 1),
        Row("Ns.A", "<Load>b__0_0", "(System.String)", 4, 1),
        Row("Ns.A/<Load>d__1", "MoveNext", "()", 8, 1),
        Row("Ns.A/<Load>d__1", "MoveNext", "()", 9, 0),
        Row("Ns.A/<>c", "<Load>b__1_0", "(System.String)", 10, 1)
      );

      Assert.That(
        result.OrderBy(r => r.LineNumber).Select(r => (r.LineNumber, r.OwnerSignature)),
        Is.EqualTo(
          new[] { (3, "(System.Int32)"), (4, "(System.Int32)"), (8, "#1"), (9, "#1"), (10, "#1") }
        )
      );
    }

    /// <summary>
    /// The same shape read from a Cobertura report, as Microsoft Code Coverage
    /// writes it: the async overload's stub isn't listed (it has no lines),
    /// only its state machine is. The two overloads are two method rows.
    /// </summary>
    [FUnitStepTest(typeof(FoldCompilerGeneratedStep))]
    public void SyncAndAsyncOverloadsInAReport_AreTwoMethods()
    {
      CoberturaClass Class(string name, string method, string signature, params int[] lines) =>
        new()
        {
          Name = name,
          Filename = "Pkg/A.cs",
          Methods =
          [
            new CoberturaMethod
            {
              Name = method,
              Signature = signature,
              Lines = lines
                .Select(l => new CoberturaLine
                {
                  Number = l,
                  Hits = 1,
                  ConditionCoverage = "",
                })
                .ToList(),
            },
          ],
        };
      var report = new CoberturaReport
      {
        Sources = ["/repo/src/core/"],
        Packages =
        [
          new CoberturaPackage
          {
            Name = "Pkg",
            Classes =
            [
              Class("Pkg.Cli", "Run", "(string[], System.Action)", 3, 4),
              Class("Pkg.Cli/<Run>d__1", "MoveNext", "()", 8, 9, 10),
            ],
          },
        ],
      };
      var entry = Catalogs.Catalog.Fixtures.Entry() with { SourceDir = "src/core/" };
      var (lines, _) = Invoke(
        FlattenCoberturaStep.Create(),
        (
          new DirectoryOf<CoberturaReport>(
            new Dictionary<string, CoberturaReport>
            {
              [$"/staged/coverage/{entry.XmlFile}"] = report,
            }
          ),
          (IEnumerable<CoverageEntryRow>)[entry],
          (IEnumerable<CoveragePackageRow>)
            [FlattenCoberturaStep.Tests.Package("Pkg", target: true, zeroHit: false)],
          (IEnumerable<SrcInventoryEntry>)FlattenCoberturaStep.Tests.Inventory,
          (IEnumerable<EntryFileRow>)[]
        )
      );

      var methods = Fold([.. lines])
        .GroupBy(r => (r.OwnerClass, r.OwnerMethod, r.OwnerSignature))
        .Select(g => (g.Key.OwnerMethod, g.Key.OwnerSignature, Lines: g.Count()))
        .OrderBy(m => m.OwnerSignature, StringComparer.Ordinal);

      Assert.That(
        methods,
        Is.EqualTo(new[] { ("Run", "#1", 3), ("Run", "(string[], System.Action)", 2) })
      );
    }

    [FUnitStepTest(typeof(FoldCompilerGeneratedStep))]
    public void UserWrittenRows_PassThrough()
    {
      var row = Fold(Row("Ns.A", "Get", "()", 3, 1)).Single();

      Assert.That(
        (row.OwnerClass, row.OwnerMethod, row.OwnerSignature, row.IsCompilerGenerated),
        Is.EqualTo(("Ns.A", "Get", "()", false))
      );
    }
  }
#endif
}
