using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1428: an explicit <c>at:</c> that spells out every timing
/// <c>CheckAt.Auto</c> derives, written before <c>Auto</c> combined with other
/// timings. Only an item declared <c>.ReadOnly()</c> and bound to a store has a
/// role the declaration fixes (the run never writes it), so only its checks,
/// observations, built-ins and groups are judged. The diagnostic's
/// <c>Keep</c> property holds what the <c>at:</c> should say instead:
/// <c>Auto</c> and the timings it doesn't derive.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RestatedAutoTimingAnalyzer : DiagnosticAnalyzer
{
  // CheckAt's flag values (Flowthru.Data.Quality.CheckAt).
  private const int PreFlightSample = 1;
  private const int PreFlightFull = 2;
  private const int BeforeRead = 16;
  private const int Auto = 64;

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.RestatedAutoTimings);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var checkAt = start.Compilation.GetTypeByMetadataName(
        CheckTimingAnalyzer.CheckAtMetadataName
      );
      if (checkAt is null)
        return;
      var datasetMetrics = start.Compilation.GetTypeByMetadataName(
        CheckTimingAnalyzer.DatasetMetricsMetadataName
      );
      start.RegisterOperationAction(
        ctx => Analyze(ctx, checkAt, datasetMetrics),
        OperationKind.Invocation
      );
    });
  }

  private static void Analyze(
    OperationAnalysisContext context,
    INamedTypeSymbol checkAt,
    INamedTypeSymbol? datasetMetrics
  )
  {
    var invocation = (IInvocationOperation)context.Operation;
    var method = invocation.TargetMethod;
    if (!ItemAnchorSymbols.IsAnchor(method.ReturnType))
      return;
    if (
      CheckTimingAnalyzer.AtArgument(invocation, checkAt, out var atSyntax) is not { } declared
      || atSyntax is null
      || declared == 0
      || (declared & Auto) != 0
    )
      return;
    // A check inside a group is judged with its group.
    if (CheckTimingAnalyzer.EnclosingGroup(invocation) is not null)
      return;
    if (!CheckTimingAnalyzer.ChainConstrainsReadOnly(invocation) || !BindsToAStore(invocation))
      return;

    var derived =
      method.Name == "CheckGroup"
        ? GroupDerived(invocation, checkAt, datasetMetrics)
        : Derived(invocation, datasetMetrics);
    if (derived is not { } auto || (declared & auto) != auto)
      return;

    var keep = Auto | (declared & ~auto);
    var properties = ImmutableDictionary<string, string?>.Empty.Add("Keep", keep.ToString());
    if (method.Parameters.FirstOrDefault(p => p.Name == "at") is { IsOptional: false })
      properties = properties.Add("AtRequired", "true");
    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.RestatedAutoTimings,
        atSyntax.GetLocation(),
        properties,
        method.Name == "CheckGroup" ? "group" : Subject(invocation),
        CheckTimingAnalyzer.Describe(declared),
        CheckTimingAnalyzer.Describe(auto),
        keep == Auto && properties.ContainsKey("AtRequired") is false
          ? "no at:"
          : "at: " + Spelled(keep)
      )
    );
  }

  /// <summary>
  /// The timings <c>Auto</c> derives for <paramref name="invocation"/>'s check
  /// on an item the run never writes; null for a call that declares none.
  /// </summary>
  private static int? Derived(IInvocationOperation invocation, INamedTypeSymbol? datasetMetrics) =>
    invocation.TargetMethod.Name switch
    {
      "CheckEach" => PreFlightSample | BeforeRead,
      "Check" => CheckTimingAnalyzer.IsDatasetCheck(invocation.TargetMethod, datasetMetrics)
        ? PreFlightFull | BeforeRead
        : PreFlightSample | BeforeRead,
      "Observe" => BeforeRead,
      "CheckExists" or "CheckConformsToSchema" => PreFlightSample,
      "CheckEveryRowDeserializes" => PreFlightFull,
      _ => null,
    };

  /// <summary>
  /// What <c>Auto</c> derives for every check a <c>CheckGroup</c> declares,
  /// when they all derive the same timings and none declares its own
  /// <c>at:</c>; null otherwise.
  /// </summary>
  private static int? GroupDerived(
    IInvocationOperation group,
    INamedTypeSymbol checkAt,
    INamedTypeSymbol? datasetMetrics
  )
  {
    var lambda = group
      .Arguments.Select(a => a.Value)
      .SelectMany(v => v.DescendantsAndSelf())
      .OfType<IAnonymousFunctionOperation>()
      .FirstOrDefault();
    if (lambda is null)
      return null;
    var derived = new HashSet<int>();
    foreach (
      var call in lambda
        .Body.Descendants()
        .OfType<IInvocationOperation>()
        .Where(c => ItemAnchorSymbols.IsAnchor(c.TargetMethod.ReturnType))
    )
    {
      if (CheckTimingAnalyzer.AtArgument(call, checkAt, out _) != Auto)
        return null;
      if (Derived(call, datasetMetrics) is not { } auto)
        return null;
      derived.Add(auto);
    }
    return derived.Count == 1 ? derived.First() : null;
  }

  /// <summary>
  /// <c>true</c> when the chain binds the item to a store: a <c>.Bind(…)</c>
  /// that doesn't keep it in memory or read it from configuration, whose roles
  /// derive other timings.
  /// </summary>
  private static bool BindsToAStore(IInvocationOperation invocation)
  {
    var bind = CheckTimingAnalyzer
      .Chain(invocation)
      .FirstOrDefault(call =>
        call.TargetMethod.Name == "Bind" && ItemAnchorSymbols.IsAnchor(call.TargetMethod.ReturnType)
      );
    if (bind is null)
      return false;
    var names = bind
      .Arguments.SelectMany(a => a.Syntax.DescendantNodesAndSelf())
      .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.SimpleNameSyntax>()
      .Select(n => n.Identifier.ValueText);
    return !names.Any(n => n is "Memory" or "FromConfiguration");
  }

  private static string Subject(IInvocationOperation invocation) =>
    invocation.TargetMethod.Name switch
    {
      "CheckExists" => "should exist",
      "CheckConformsToSchema" => "should conform to the schema",
      "CheckEveryRowDeserializes" => "every row should deserialize",
      _ => CheckTimingAnalyzer.Label(invocation),
    };

  private static string Spelled(int timings) =>
    string.Join(
      " | ",
      CheckTimingAnalyzer
        .Describe(timings)
        .Split(new[] { " | " }, System.StringSplitOptions.None)
        .Select(name => "CheckAt." + name)
    );
}
