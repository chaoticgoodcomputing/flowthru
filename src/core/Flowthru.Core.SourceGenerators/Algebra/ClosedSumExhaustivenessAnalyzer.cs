using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.SourceGenerators.Algebra;

/// <summary>
/// FT0001 — closed-sum exhaustiveness. Flags <c>switch</c>
/// expressions over a Flowthru closed-sum type
/// (<c>PreFlightError</c>, <c>RuntimeError</c>,
/// <c>ServiceDependency</c>, <c>Validated&lt;TError, TValue&gt;</c>,
/// <c>EffResult&lt;A&gt;</c>, <c>StepResult</c>,
/// <c>DependencyAnalyzer.Result</c>) that don't include every
/// nested-record case as an arm. The closed-sum invariant — "every
/// case is matched, additions to the sum surface as build failures
/// at every consumer" — is the load-bearing property of the FP shape
/// per §2.5.
/// </summary>
/// <remarks>
/// <para>
/// Heuristic: the analyzer recognises a closed sum as an abstract record
/// (declared via <c>public abstract record X { …; }</c>) with at least
/// two nested derivations, or an environment type (one implementing
/// <c>IClosedEnvironment</c>) with at least one. A case is any
/// non-abstract nested type deriving from the sum, sealed or not, the
/// same set the runtime selects environments from (see
/// <see cref="ClosedSum.Cases"/>). This matches every Flowthru
/// closed-sum declaration shape — see <c>PreFlightError</c>'s file for
/// the canonical example.
/// </para>
/// <para>
/// Trigger: any <c>switch</c> expression whose governing-expression
/// type is the closed-sum base. The analyzer walks the arms and
/// reports, as an error, each case no unguarded arm matches
/// unconditionally. <c>A or B</c> covers both
/// cases. A <c>_</c> arm does not silence it, whether it throws or
/// produces a value (ADR 0011): a forgotten case must fail the build,
/// so a shared default is written as an or-pattern naming its cases.
/// User environment types
/// (<c>abstract record Deployment { private Deployment() { } … }</c>)
/// have the same shape and are covered the same way.
/// </para>
/// <para>
/// C# reports CS8509 on every switch over an abstract record, even a
/// complete one, because it can't know the hierarchy is closed.
/// <see cref="ExhaustiveClosedSumSuppressor"/> removes CS8509 from the
/// switches this analyzer finds complete, so a complete switch needs
/// no <c>_</c> arm.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ClosedSumExhaustivenessAnalyzer : DiagnosticAnalyzer
{
  /// <summary>
  /// FT0001 diagnostic descriptor. Surfaced to consumers via the
  /// <c>Flowthru.Diagnostics.FlowthruDiagnosticCodes.ExhaustiveMatchRequired</c>
  /// constant.
  /// </summary>
  public static readonly DiagnosticDescriptor Ft0001 =
    new(
      id: "FT0001",
      title: "Closed-sum match must be exhaustive",
      messageFormat: "Switch expression over closed sum '{0}' is missing case '{1}'. "
        + "Closed sums in Flowthru require exhaustive matching — adding a new variant must "
        + "fail the build at every consumer until handled.",
      category: "Flowthru.Algebra",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "Flowthru's closed sums (PreFlightError, RuntimeError, ServiceDependency, etc.) define every "
        + "valid case at the algebra boundary. Non-exhaustive matches defeat the design's "
        + "intent: that adding a new variant surfaces as a compile diagnostic everywhere it "
        + "must be handled."
    );

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(Ft0001);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterOperationAction(AnalyzeSwitchExpression, OperationKind.SwitchExpression);
  }

  private static void AnalyzeSwitchExpression(OperationAnalysisContext context)
  {
    var switchOperation = (ISwitchExpressionOperation)context.Operation;
    if (ClosedSum.Analyze(switchOperation) is not { } analysis)
      return;

    var switchKeyword = ((SwitchExpressionSyntax)switchOperation.Syntax).SwitchKeyword;
    foreach (var caseType in analysis.Missing)
    {
      context.ReportDiagnostic(
        Diagnostic.Create(Ft0001, switchKeyword.GetLocation(), analysis.Sum.Name, caseType.Name)
      );
    }
  }
}

/// <summary>
/// The closed-sum recognition and arm-coverage logic shared by
/// <see cref="ClosedSumExhaustivenessAnalyzer"/> (FT0001) and
/// <see cref="ExhaustiveClosedSumSuppressor"/>, so the analyzer and the
/// suppressor can never disagree about whether a switch is complete.
/// </summary>
public static class ClosedSum
{
  /// <summary>The closed sum a switch governs and the cases it leaves unhandled.</summary>
  public sealed record Coverage(INamedTypeSymbol Sum, IReadOnlyList<INamedTypeSymbol> Missing);

  /// <summary>
  /// Returns the coverage of <paramref name="switchOperation"/> when its
  /// governing type is a closed sum, otherwise <c>null</c>. An arm with a
  /// <c>when</c> guard covers nothing. A <c>_</c> arm covers nothing
  /// either, whether it throws or produces a value: a forgotten case must
  /// fail the build, so every case is named (ADR 0011).
  /// </summary>
  public static Coverage? Analyze(ISwitchExpressionOperation switchOperation)
  {
    if (switchOperation.Value.Type is not INamedTypeSymbol governingType)
      return null;
    var sum = governingType.OriginalDefinition;
    var cases = Cases(sum);
    if (cases.Count == 0)
      return null;

    var covered = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
    foreach (var arm in switchOperation.Arms)
    {
      if (arm.Guard is not null)
        continue;
      foreach (var type in CoveredTypes(arm.Pattern))
      {
        if (type is INamedTypeSymbol named)
          covered.Add(named.OriginalDefinition);
      }
    }

    return new Coverage(sum, cases.Where(c => !covered.Contains(c)).ToList());
  }

  /// <summary>
  /// The cases of <paramref name="sum"/>, or an empty list when it isn't a
  /// closed sum. A case is a non-abstract class or record nested directly in
  /// the sum and deriving from it, sealed or not: the same set
  /// <c>CatalogAbstract&lt;TEnv&gt;.SelectEnvironment</c> chooses from. Two
  /// shapes are sums: an environment type (one implementing
  /// <c>IClosedEnvironment</c>) with at least one case, and any other
  /// abstract record with at least two. Callers pass the
  /// <see cref="INamedTypeSymbol.OriginalDefinition"/> so generic sums
  /// (<c>Validated&lt;E, V&gt;</c>) resolve to their type-parameter-bearing
  /// nested records.
  /// </summary>
  /// <remarks>
  /// An environment type declares itself closed, so one case already makes
  /// a sum, and adding the second fails every switch that misses it. An
  /// unmarked abstract record with one nested derivation is more likely a
  /// base type with a default implementation than a sum.
  /// </remarks>
  public static IReadOnlyList<INamedTypeSymbol> Cases(INamedTypeSymbol sum)
  {
    if (!sum.IsAbstract || sum.IsSealed)
      return [];
    var environment = IsEnvironment(sum);
    if (!environment && !sum.IsRecord)
      return [];
    var cases = sum.GetTypeMembers()
      .Where(t => t.TypeKind == TypeKind.Class && !t.IsAbstract && DerivesFrom(t, sum))
      .ToList();
    return cases.Count >= (environment ? 1 : 2) ? cases : [];
  }

  /// <summary>
  /// True when <paramref name="type"/> implements
  /// <c>Flowthru.Data.Catalog.IClosedEnvironment</c>.
  /// </summary>
  public static bool IsEnvironment(INamedTypeSymbol type) =>
    type.AllInterfaces.Any(i =>
      i.Name == "IClosedEnvironment"
      && i.ContainingNamespace.ToDisplayString() == "Flowthru.Data.Catalog"
    );

  /// <summary>
  /// True when no case can be added outside <paramref name="sum"/>: every
  /// constructor is private. The record copy constructor
  /// (<c>protected Sum(Sum original)</c>) is compiler-synthesized and
  /// ignored. A sum without a declared constructor gets an implicit
  /// protected one, so it is open. A sum read from metadata may show no
  /// constructors at all, because private members are not imported; that
  /// means every constructor is private. An interface is never closed:
  /// anything can implement it.
  /// </summary>
  public static bool IsClosed(INamedTypeSymbol sum) =>
    sum.TypeKind == TypeKind.Class
    && sum.InstanceConstructors.Where(c => !IsRecordCopyConstructor(c, sum))
      .All(c => c.DeclaredAccessibility == Accessibility.Private);

  private static bool IsRecordCopyConstructor(IMethodSymbol constructor, INamedTypeSymbol sum) =>
    constructor.Parameters.Length == 1
    && SymbolEqualityComparer.Default.Equals(
      constructor.Parameters[0].Type.OriginalDefinition,
      sum
    );

  private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol candidateBase)
  {
    if (candidateBase.TypeKind == TypeKind.Interface)
      return type.AllInterfaces.Any(i =>
        SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, candidateBase)
      );
    var current = type.BaseType;
    while (current is not null)
    {
      if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, candidateBase))
        return true;
      current = current.BaseType;
    }
    return false;
  }

  /// <summary>
  /// The types an arm's pattern matches unconditionally: <c>T</c>,
  /// <c>T name</c>, <c>T { }</c>, and each side of <c>A or B</c>.
  /// Property or positional sub-patterns narrow the match, so
  /// <c>T { X: 1 }</c> covers nothing.
  /// </summary>
  private static IEnumerable<ITypeSymbol> CoveredTypes(IPatternOperation pattern) =>
    pattern switch
    {
      ITypePatternOperation type => [type.MatchedType],
      IDeclarationPatternOperation { MatchedType: { } matched } => [matched],
      IRecursivePatternOperation recursive
        when recursive.PropertySubpatterns.IsEmpty && recursive.DeconstructionSubpatterns.IsEmpty =>
        [recursive.MatchedType],
      IBinaryPatternOperation { OperatorKind: BinaryOperatorKind.Or } or => CoveredTypes(
          or.LeftPattern
        )
        .Concat(CoveredTypes(or.RightPattern)),
      _ => [],
    };
}
