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
/// Reports explicit check timings (<c>at:</c>) the engine can't honor:
/// FT1402 for a dataset check on a pre-flight sample, FT1403 for
/// <c>BeforeWrite</c>/<c>AfterWrite</c> on an item constrained
/// <c>.ReadOnly()</c>, FT1404 for a resource check outside pre-flight
/// and on-demand, FT1407 for a built-in check outside the timings it can
/// run at (or a write target on a read-only item, grouped or not), FT1408
/// for an observation at a pre-flight sample or a write timing on a
/// read-only item, and FT1409 for a grouped check whose own
/// <c>at:</c> shares no timing with its group's.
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
  private const int Auto = 64;
  private const int ResourceTimings = PreFlightSample | PreFlightFull | OnDemand;
  private const int Writes = BeforeWrite | AfterWrite;

  internal const string CheckAtMetadataName = "Flowthru.Data.Quality.CheckAt";
  internal const string DatasetMetricsMetadataName = "Flowthru.Data.Quality.DatasetMetrics`1";
  private const string ResourceChecksMetadataName = "Flowthru.Data.Quality.ResourceChecks`1";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(
      CatalogDiagnostics.SampledDatasetCheck,
      CatalogDiagnostics.WriteTimingOnReadOnlyItem,
      CatalogDiagnostics.ResourceCheckTiming,
      CatalogDiagnostics.BuiltinCheckTiming,
      CatalogDiagnostics.ObservationTiming,
      CatalogDiagnostics.GroupedCheckSharesNoTiming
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
      if (at is { } requested && (requested & ~(ResourceTimings | Auto)) != 0)
        Report(
          context,
          CatalogDiagnostics.ResourceCheckTiming,
          atSyntax,
          invocation,
          Keep(invocation, atSyntax, requested & (ResourceTimings | Auto)),
          Label(invocation),
          Describe(requested & ~(ResourceTimings | Auto))
        );
      return;
    }

    if (!ReturnsAnchor(method, symbols))
      return;

    if (method.Name == "Observe")
    {
      AnalyzeObservation(context, invocation, at, atSyntax);
      return;
    }

    var builtin = BuiltinLabel(method.Name);
    var group = EnclosingGroup(invocation);
    if (
      (builtin is not null || method.Name is "Check" or "CheckEach")
      && group is not null
      && at is { } own
      && AtArgument(group, symbols.CheckAt, out _) is { } groupAt
      && GroupConflict(own, groupAt) is { } conflict
    )
    {
      Report(
        context,
        CatalogDiagnostics.GroupedCheckSharesNoTiming,
        atSyntax,
        invocation,
        Keep(invocation, atSyntax, 0),
        builtin ?? Label(invocation),
        Describe(own),
        Describe(groupAt),
        conflict
      );
      return;
    }

    if (builtin is not null)
    {
      AnalyzeBuiltin(context, invocation, builtin, at, atSyntax, symbols.CheckAt);
      return;
    }

    if (method.Name == "Check" && IsDatasetCheck(method, symbols))
    {
      var effective = Effective(invocation, at, symbols.CheckAt);
      if (effective is { } sampled && (sampled & PreFlightSample) != 0)
        Report(
          context,
          CatalogDiagnostics.SampledDatasetCheck,
          atSyntax,
          invocation,
          at is { } declared && (declared & PreFlightSample) != 0
            ? Keep(invocation, atSyntax, (declared & ~PreFlightSample) | PreFlightFull)
            : ImmutableDictionary<string, string?>.Empty,
          Label(invocation)
        );
    }

    // Write timings on a read-only item: judged on the call that declares
    // the set (a check outside a group, the group itself, or a check with its
    // own at: inside an Auto group).
    if (
      method.Name is "Check" or "CheckEach" or "CheckGroup"
      && at is { } writes
      && (writes & Writes) != 0
      && (
        group is null
          ? ChainConstrainsReadOnly(invocation)
          : AtArgument(group, symbols.CheckAt, out _) == Auto && ChainConstrainsReadOnly(group)
      )
    )
    {
      Report(
        context,
        CatalogDiagnostics.WriteTimingOnReadOnlyItem,
        atSyntax,
        invocation,
        Keep(invocation, atSyntax, writes & ~Writes),
        method.Name == "CheckGroup" ? "group" : Label(invocation),
        Describe(writes & Writes)
      );
    }
  }

  /// <summary>
  /// FT1408: an observation's own <c>at:</c> asks for a pre-flight sample, or
  /// a write timing on a read-only item. Observations can't be grouped, so
  /// only the call's own set counts.
  /// </summary>
  private static void AnalyzeObservation(
    OperationAnalysisContext context,
    IInvocationOperation invocation,
    int? at,
    SyntaxNode? atSyntax
  )
  {
    if (at is not { } own || (own & ~Auto) == 0)
      return;
    var sampled = own & PreFlightSample;
    var writes = (own & Writes) != 0 && ChainConstrainsReadOnly(invocation) ? own & Writes : 0;
    if (sampled == 0 && writes == 0)
      return;

    var reasons = new List<string>();
    if (sampled != 0)
      reasons.Add(
        "a pre-flight sample doesn't describe the stored data, so it can't observe at "
          + "PreFlightSample (use PreFlightFull)"
      );
    if (writes != 0)
      reasons.Add(
        $"the item is declared .ReadOnly(), so it is never written and can't be "
          + $"observed at {Describe(writes)}"
      );
    var keep = own & ~(sampled | writes);
    if (sampled != 0)
      keep |= PreFlightFull;
    Report(
      context,
      CatalogDiagnostics.ObservationTiming,
      atSyntax,
      invocation,
      Keep(invocation, atSyntax, keep),
      Label(invocation),
      string.Join("; ", reasons) + "."
    );
  }

  /// <summary>
  /// The properties that tell the timing code fix what to write: <c>Keep</c>,
  /// the flags the call's own <c>at:</c> should hold (0 drops it), and
  /// <c>AtRequired</c> when the parameter has no default to drop back to.
  /// Empty when the call wrote no <c>at:</c>.
  /// </summary>
  private static ImmutableDictionary<string, string?> Keep(
    IInvocationOperation invocation,
    SyntaxNode? atSyntax,
    int keep
  )
  {
    if (atSyntax is null)
      return ImmutableDictionary<string, string?>.Empty;
    var properties = ImmutableDictionary<string, string?>.Empty.Add("Keep", keep.ToString());
    var parameter = invocation.TargetMethod.Parameters.FirstOrDefault(p => p.Name == "at");
    return parameter is { IsOptional: false } ? properties.Add("AtRequired", "true") : properties;
  }

  /// <summary>The label of the built-in check an anchor method declares, or null.</summary>
  private static string? BuiltinLabel(string methodName) =>
    methodName switch
    {
      "CheckExists" => "should exist",
      "CheckConformsToSchema" => "should conform to the schema",
      "CheckEveryRowDeserializes" => DeserializesLabel,
      "CheckWriteTarget" => WriteTargetLabel,
      _ => null,
    };

  private const string DeserializesLabel = "every row should deserialize";
  private const string WriteTargetLabel = "write target should be reachable";

  /// <summary>
  /// FT1407: a built-in's effective timings (its <c>at:</c>, narrowed by its
  /// group) outside the ones it can run at, or a write target on a read-only
  /// item. The diagnostic's properties tell the code fix what to do:
  /// <c>Fix=Narrow</c> with <c>Keep</c> (the honorable flags of the call's own
  /// <c>at:</c>), or <c>Fix=Remove</c> (drop the call).
  /// </summary>
  private static void AnalyzeBuiltin(
    OperationAnalysisContext context,
    IInvocationOperation invocation,
    string label,
    int? own,
    SyntaxNode? atSyntax,
    INamedTypeSymbol checkAt
  )
  {
    if (
      label == WriteTargetLabel
      && ChainConstrainsReadOnly(EnclosingGroup(invocation) ?? invocation)
    )
    {
      context.ReportDiagnostic(
        Diagnostic.Create(
          CatalogDiagnostics.BuiltinCheckTiming,
          invocation.Syntax.GetLocation(),
          ImmutableDictionary<string, string?>.Empty.Add("Fix", "Remove"),
          label,
          "the item is declared .ReadOnly(), so it has no write target to probe. "
            + "Remove .CheckWriteTarget()."
        )
      );
      return;
    }

    var allowed =
      label == DeserializesLabel
        ? PreFlightFull | OnDemand
        : PreFlightSample | PreFlightFull | OnDemand;
    if (
      Effective(invocation, own, checkAt) is not { } effective
      || (effective & ~(allowed | Auto)) == 0
    )
      return;
    var reason =
      label == DeserializesLabel
        ? "it reads every row, so it runs only at PreFlightFull or OnDemand"
        : "it probes the store, so it runs only at PreFlightSample, PreFlightFull or OnDemand";
    var properties = ImmutableDictionary<string, string?>.Empty;
    if (atSyntax is not null && own is { } declared && (declared & ~Auto) != 0)
      properties = properties
        .Add("Fix", "Narrow")
        .Add("Keep", (declared & (allowed | Auto)).ToString());
    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.BuiltinCheckTiming,
        (atSyntax ?? invocation.Syntax).GetLocation(),
        properties,
        label,
        $"{reason}, not {Describe(effective & ~(allowed | Auto))}."
      )
    );
  }

  private static bool ReturnsAnchor(IMethodSymbol method, Symbols symbols) =>
    symbols.Anchor is not null && ItemAnchorSymbols.IsAnchor(method.ReturnType);

  private static bool IsResourceCheck(IMethodSymbol method, Symbols symbols) =>
    method.Name == "Check"
    && symbols.ResourceChecks is not null
    && SymbolEqualityComparer.Default.Equals(
      method.ContainingType?.OriginalDefinition,
      symbols.ResourceChecks
    );

  private static bool IsDatasetCheck(IMethodSymbol method, Symbols symbols) =>
    IsDatasetCheck(method, symbols.DatasetMetrics);

  /// <summary><c>true</c> when <paramref name="method"/> is a dataset <c>Check</c>: its condition takes the metric builder.</summary>
  internal static bool IsDatasetCheck(IMethodSymbol method, INamedTypeSymbol? datasetMetrics) =>
    datasetMetrics is not null
    && method.Parameters.Any(p =>
      p.Name == "condition"
      && p.Type is INamedTypeSymbol { TypeArguments.Length: > 0 } func
      && SymbolEqualityComparer.Default.Equals(
        (func.TypeArguments[0] as INamedTypeSymbol)?.OriginalDefinition,
        datasetMetrics
      )
    );

  /// <summary>The constant <c>at:</c> value; Auto when defaulted, null when not constant.</summary>
  internal static int? AtArgument(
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
      return Auto;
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
    return WithinGroup(own.Value, groupAt.Value);
  }

  /// <summary>
  /// The set a check declared as <paramref name="own"/> in a group with
  /// <paramref name="group"/> runs at, as <c>CheckTimings.WithinGroup</c>
  /// computes it; null when that throws.
  /// </summary>
  private static int? WithinGroup(int own, int group)
  {
    if (own == Auto)
      return group;
    if (group == Auto)
      return own;
    var ownDerives = (own & Auto) != 0;
    var groupDerives = (group & Auto) != 0;
    var ownExplicit = own & ~Auto;
    var groupExplicit = group & ~Auto;
    if (ownDerives && groupDerives)
      return Auto | (ownExplicit & groupExplicit);
    if (!ownDerives && !groupDerives)
      return (ownExplicit & groupExplicit) == 0 ? null : ownExplicit & groupExplicit;
    var named = ownDerives ? groupExplicit : ownExplicit;
    var beside = ownDerives ? ownExplicit : groupExplicit;
    return (named & ~beside) == 0 ? named : null;
  }

  /// <summary>
  /// Why a check declared as <paramref name="own"/> can't sit in a group with
  /// <paramref name="group"/>; null when it can.
  /// </summary>
  private static string? GroupConflict(int own, int group)
  {
    if (WithinGroup(own, group) is not null)
      return null;
    return (own & Auto) == 0 && (group & Auto) == 0
      ? "they share no timing, so it would run nowhere"
      : "only one of them holds Auto, and whether Auto includes the timings the other names "
        + "depends on the item's role in the run";
  }

  /// <summary>The <c>CheckGroup</c> call whose group lambda declares <paramref name="invocation"/>.</summary>
  internal static IInvocationOperation? EnclosingGroup(IInvocationOperation invocation)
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
  /// calls <c>.ReadOnly()</c>.
  /// </summary>
  internal static bool ChainConstrainsReadOnly(IInvocationOperation invocation) =>
    Chain(invocation)
      .Any(call =>
        call.TargetMethod.Name == ItemDeclarationSyntax.ReadOnly
        && call.Arguments.Length == (call.TargetMethod.IsExtensionMethod ? 1 : 0)
      );

  /// <summary>Every call in the fluent chain through <paramref name="invocation"/>.</summary>
  internal static IEnumerable<IInvocationOperation> Chain(IInvocationOperation invocation)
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

  internal static string Label(IInvocationOperation invocation) =>
    invocation.Arguments.FirstOrDefault(a => a.Parameter?.Name == "label")?.Value.ConstantValue
      is { HasValue: true, Value: string label }
      ? label
      : invocation.TargetMethod.Name;

  internal static string Describe(int timings)
  {
    var names = new List<string>();
    if ((timings & Auto) != 0)
      names.Add("Auto");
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
    return names.Count == 0 ? "no timing" : string.Join(" | ", names);
  }

  private static void Report(
    OperationAnalysisContext context,
    DiagnosticDescriptor descriptor,
    SyntaxNode? atSyntax,
    IInvocationOperation invocation,
    ImmutableDictionary<string, string?> properties,
    params object[] args
  ) =>
    context.ReportDiagnostic(
      Diagnostic.Create(descriptor, (atSyntax ?? invocation.Syntax).GetLocation(), properties, args)
    );
}
