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
/// Heuristic: the analyzer recognises a closed sum as a non-record
/// abstract record (declared via <c>public abstract record X { …; }</c>)
/// with at least two nested <c>sealed record</c> derivations. This
/// matches every Flowthru closed-sum declaration shape — see
/// <c>PreFlightError</c>'s file for the canonical example.
/// </para>
/// <para>
/// Trigger: any <c>switch</c> expression whose governing-expression
/// type is the closed-sum base. The analyzer walks the arms and
/// reports, as an error, each nested <c>sealed record</c> case no
/// unguarded arm matches unconditionally. <c>A or B</c> covers both
/// cases. A <c>_</c> arm does not silence it (ADR 0011): a forgotten
/// case must fail the build. User environment types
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
internal static class ClosedSum
{
  /// <summary>The closed sum a switch governs and the cases it leaves unhandled.</summary>
  internal sealed record Coverage(INamedTypeSymbol Sum, IReadOnlyList<INamedTypeSymbol> Missing);

  /// <summary>
  /// Returns the coverage of <paramref name="switchOperation"/> when its
  /// governing type is a closed sum, otherwise <c>null</c>. An arm with a
  /// <c>when</c> guard covers nothing. A <c>_ =&gt; throw …</c> arm covers
  /// nothing either: it is the unreachable workaround CS8509 forced, and
  /// it must not hide a forgotten case. A <c>_</c> arm that produces a
  /// value is a deliberate default for every other case, so the switch is
  /// not checked (<c>null</c>).
  /// </summary>
  public static Coverage? Analyze(ISwitchExpressionOperation switchOperation)
  {
    if (switchOperation.Value.Type is not INamedTypeSymbol governingType)
      return null;
    var sum = governingType.OriginalDefinition;
    var cases = Cases(sum);
    if (cases.Count == 0)
      return null;
    if (switchOperation.Arms.Any(IsDeliberateDefault))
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
  /// Recognise the closed-sum shape: an abstract non-sealed record (the
  /// umbrella) with at least two nested sealed-record cases. Callers pass
  /// the <see cref="INamedTypeSymbol.OriginalDefinition"/> so generic sums
  /// (<c>Validated&lt;E, V&gt;</c>) resolve to their type-parameter-bearing
  /// nested records.
  /// </summary>
  private static IReadOnlyList<INamedTypeSymbol> Cases(INamedTypeSymbol sum)
  {
    if (!sum.IsRecord || !sum.IsAbstract || sum.IsSealed)
      return [];
    var cases = sum.GetTypeMembers()
      .Where(t => t.IsRecord && t.IsSealed && InheritsFrom(t, sum))
      .ToList();
    return cases.Count >= 2 ? cases : [];
  }

  /// <summary>
  /// True when no case can be added outside <paramref name="sum"/>: every
  /// constructor is private. The record copy constructor
  /// (<c>protected Sum(Sum original)</c>) is compiler-synthesized and
  /// ignored. A sum without a declared constructor gets an implicit
  /// protected one, so it is open. A sum read from metadata may show no
  /// constructors at all, because private members are not imported; that
  /// means every constructor is private.
  /// </summary>
  public static bool IsClosed(INamedTypeSymbol sum) =>
    sum
      .InstanceConstructors.Where(c => !IsRecordCopyConstructor(c, sum))
      .All(c => c.DeclaredAccessibility == Accessibility.Private);

  private static bool IsRecordCopyConstructor(IMethodSymbol constructor, INamedTypeSymbol sum) =>
    constructor.Parameters.Length == 1
    && SymbolEqualityComparer.Default.Equals(
      constructor.Parameters[0].Type.OriginalDefinition,
      sum
    );

  private static bool IsDeliberateDefault(ISwitchExpressionArmOperation arm) =>
    arm.Guard is null
    && arm.Pattern is IDiscardPatternOperation
    && arm.Syntax is SwitchExpressionArmSyntax { Expression: not ThrowExpressionSyntax };

  private static bool InheritsFrom(INamedTypeSymbol type, INamedTypeSymbol candidateBase)
  {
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
