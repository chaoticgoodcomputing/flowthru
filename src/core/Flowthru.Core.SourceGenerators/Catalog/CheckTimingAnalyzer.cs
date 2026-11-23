using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Reports explicit check timings (<c>at:</c>) the engine can't honor
/// (ADR 0013): FT1402 for a dataset check on a pre-flight sample, FT1403 for
/// <c>BeforeWrite</c>/<c>AfterWrite</c> on an item constrained
/// <c>CanWrite = false</c>, and FT1404 for a resource check outside pre-flight
/// and on-demand.
/// </summary>
/// <remarks>
/// Only constant <c>at:</c> values are judged; the engine still drops the
/// impossible cells of a computed one at run time.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CheckTimingAnalyzer : DiagnosticAnalyzer
{
  // CheckAt's flag values (Flowthru.Data.Quality.CheckAt).
  private const int PreFlightSample = 1;
  private const int PreFlightFull = 2;
  private const int BeforeWrite = 4;
  private const int AfterWrite = 8;
  private const int OnDemand = 32;
  private const int ResourceTimings = PreFlightSample | PreFlightFull | OnDemand;

  private const string CheckAtMetadataName = "Flowthru.Data.Quality.CheckAt";
  private const string DatasetMetricsMetadataName = "Flowthru.Data.Quality.DatasetMetrics`1";
  private const string ResourceChecksMetadataName = "Flowthru.Data.Quality.ResourceChecks`1";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(
      CatalogDiagnostics.SampledDatasetCheck,
      CatalogDiagnostics.WriteTimingOnReadOnlyItem,
      CatalogDiagnostics.ResourceCheckTiming
    );

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var checkAt = start.Compilation.GetTypeByMetadataName(CheckAtMetadataName);
      if (checkAt is null)
        return;
      var symbols = new Symbols(
        checkAt,
        start.Compilation.GetTypeByMetadataName(RowItemValueCheckAnalyzer.ItemAnchorMetadataName),
        start.Compilation.GetTypeByMetadataName(DatasetMetricsMetadataName),
        start.Compilation.GetTypeByMetadataName(ResourceChecksMetadataName)
      );
      start.RegisterOperationAction(ctx => Analyze(ctx, symbols), OperationKind.Invocation);
    });
  }

  private sealed class Symbols(
    INamedTypeSymbol checkAt,
    INamedTypeSymbol? anchor,
    INamedTypeSymbol? datasetMetrics,
    INamedTypeSymbol? resourceChecks
  )
  {
    public INamedTypeSymbol CheckAt { get; } = checkAt;
    public INamedTypeSymbol? Anchor { get; } = anchor;
    public INamedTypeSymbol? DatasetMetrics { get; } = datasetMetrics;
    public INamedTypeSymbol? ResourceChecks { get; } = resourceChecks;
  }

  private static void Analyze(OperationAnalysisContext context, Symbols symbols)
  {
    var invocation = (IInvocationOperation)context.Operation;
    var method = invocation.TargetMethod;
    var at = AtArgument(invocation, symbols.CheckAt, out var atSyntax);

    if (IsResourceCheck(method, symbols))
    {
      if (at is { } requested && (requested & ~ResourceTimings) != 0)
        Report(
          context,
          CatalogDiagnostics.ResourceCheckTiming,
          atSyntax,
          invocation,
          Label(invocation),
          Describe(requested & ~ResourceTimings)
        );
      return;
    }

    if (!ReturnsAnchor(method, symbols))
      return;

    if (method.Name == "Check" && IsDatasetCheck(method, symbols))
    {
      var effective = Effective(invocation, at, symbols.CheckAt);
      if (effective is { } sampled && (sampled & PreFlightSample) != 0)
        Report(
          context,
          CatalogDiagnostics.SampledDatasetCheck,
          atSyntax,
          invocation,
          Label(invocation)
        );
    }

    // Write timings on a read-only item: judged on the call that declares
    // the set (a check outside a group, or the group itself).
    if (
      method.Name is "Check" or "CheckEach" or "CheckGroup"
      && at is { } writes
      && (writes & (BeforeWrite | AfterWrite)) != 0
      && EnclosingGroup(invocation) is null
      && ChainConstrainsReadOnly(invocation)
    )
    {
      Report(
        context,
        CatalogDiagnostics.WriteTimingOnReadOnlyItem,
        atSyntax,
        invocation,
        method.Name == "CheckGroup" ? "group" : Label(invocation),
        Describe(writes & (BeforeWrite | AfterWrite))
      );
    }
  }

  private static bool ReturnsAnchor(IMethodSymbol method, Symbols symbols) =>
    symbols.Anchor is not null
    && SymbolEqualityComparer.Default.Equals(
      (method.ReturnType as INamedTypeSymbol)?.OriginalDefinition,
      symbols.Anchor
    );

  private static bool IsResourceCheck(IMethodSymbol method, Symbols symbols) =>
    method.Name == "Check"
    && symbols.ResourceChecks is not null
    && SymbolEqualityComparer.Default.Equals(
      method.ContainingType?.OriginalDefinition,
      symbols.ResourceChecks
    );

  private static bool IsDatasetCheck(IMethodSymbol method, Symbols symbols) =>
    symbols.DatasetMetrics is not null
    && method.Parameters.Any(p =>
      p.Name == "condition"
      && p.Type is INamedTypeSymbol { TypeArguments.Length: > 0 } func
      && SymbolEqualityComparer.Default.Equals(
        (func.TypeArguments[0] as INamedTypeSymbol)?.OriginalDefinition,
        symbols.DatasetMetrics
      )
    );

  /// <summary>The constant <c>at:</c> value; 0 (Auto) when defaulted, null when not constant.</summary>
  private static int? AtArgument(
    IInvocationOperation invocation,
    INamedTypeSymbol checkAt,
    out SyntaxNode? syntax
  )
  {
    syntax = null;
    var argument = invocation.Arguments.FirstOrDefault(a =>
      a.Parameter is { Name: "at" } p && SymbolEqualityComparer.Default.Equals(p.Type, checkAt)
    );
    if (argument is null)
      return null;
    if (argument.ArgumentKind == ArgumentKind.DefaultValue)
      return 0;
    syntax = argument.Syntax;
    return argument.Value.ConstantValue is { HasValue: true, Value: int value } ? value : null;
  }

  /// <summary>
  /// The timings a check effectively asks for: its own <c>at:</c>, narrowed by
  /// the <c>CheckGroup</c> it is declared in, if any.
  /// </summary>
  private static int? Effective(IInvocationOperation invocation, int? own, INamedTypeSymbol checkAt)
  {
    if (EnclosingGroup(invocation) is not { } group)
      return own;
    var groupAt = AtArgument(group, checkAt, out _);
    if (groupAt is null || own is null)
      return null;
    return own == 0 ? groupAt : own & groupAt;
  }

  /// <summary>The <c>CheckGroup</c> call whose group lambda declares <paramref name="invocation"/>.</summary>
  private static IInvocationOperation? EnclosingGroup(IInvocationOperation invocation)
  {
    for (var node = invocation.Parent; node is not null; node = node.Parent)
    {
      if (node is not IAnonymousFunctionOperation)
        continue;
      for (var outer = node.Parent; outer is not null; outer = outer.Parent)
      {
        if (outer is IInvocationOperation call)
          return call.TargetMethod.Name == "CheckGroup" ? call : null;
      }
      return null;
    }
    return null;
  }

  /// <summary>
  /// <c>true</c> when the fluent chain <paramref name="invocation"/> belongs to
  /// calls <c>.Constrain(t =&gt; t with { CanWrite = false })</c>.
  /// </summary>
  private static bool ChainConstrainsReadOnly(IInvocationOperation invocation) =>
    Chain(invocation)
      .Any(call =>
        call.TargetMethod.Name == "Constrain"
        && call.Arguments.Any(a =>
          a.Syntax.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Any(assign =>
              assign.Left is IdentifierNameSyntax { Identifier.ValueText: "CanWrite" }
              && assign.Right.IsKind(SyntaxKind.FalseLiteralExpression)
            )
        )
      );

  /// <summary>Every call in the fluent chain through <paramref name="invocation"/>.</summary>
  private static IEnumerable<IInvocationOperation> Chain(IInvocationOperation invocation)
  {
    // Up to the outermost call of the chain.
    var top = invocation;
    while (Outer(top) is { } outer)
      top = outer;
    // Down through every receiver.
    for (IInvocationOperation? call = top; call is not null; call = Receiver(call))
      yield return call;
  }

  private static IInvocationOperation? Receiver(IInvocationOperation call)
  {
    var receiver =
      call.Instance
      ?? (
        call.TargetMethod.IsExtensionMethod && call.Arguments.Length > 0
          ? call.Arguments[0].Value
          : null
      );
    while (receiver is IConversionOperation conversion)
      receiver = conversion.Operand;
    return receiver as IInvocationOperation;
  }

  private static IInvocationOperation? Outer(IInvocationOperation call)
  {
    IOperation node = call;
    while (node.Parent is IConversionOperation conversion)
      node = conversion;
    return node.Parent switch
    {
      IInvocationOperation parent when ReferenceEquals(parent.Instance, node) => parent,
      IArgumentOperation { Parent: IInvocationOperation parent } argument
        when parent.TargetMethod.IsExtensionMethod
          && ReferenceEquals(parent.Arguments[0], argument) => parent,
      _ => null,
    };
  }

  private static string Label(IInvocationOperation invocation) =>
    invocation.Arguments.FirstOrDefault(a => a.Parameter?.Name == "label")?.Value.ConstantValue
      is { HasValue: true, Value: string label }
      ? label
      : invocation.TargetMethod.Name;

  private static string Describe(int timings)
  {
    var names = new List<string>();
    if ((timings & PreFlightSample) != 0)
      names.Add("PreFlightSample");
    if ((timings & PreFlightFull) != 0)
      names.Add("PreFlightFull");
    if ((timings & BeforeWrite) != 0)
      names.Add("BeforeWrite");
    if ((timings & AfterWrite) != 0)
      names.Add("AfterWrite");
    if ((timings & 16) != 0)
      names.Add("BeforeRead");
    if ((timings & OnDemand) != 0)
      names.Add("OnDemand");
    return string.Join(" | ", names);
  }

  private static void Report(
    OperationAnalysisContext context,
    DiagnosticDescriptor descriptor,
    SyntaxNode? atSyntax,
    IInvocationOperation invocation,
    params object[] args
  ) =>
    context.ReportDiagnostic(
      Diagnostic.Create(descriptor, (atSyntax ?? invocation.Syntax).GetLocation(), args)
    );
}
