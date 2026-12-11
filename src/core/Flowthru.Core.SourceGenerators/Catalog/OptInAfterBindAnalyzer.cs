using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1417: a capability opt-in called after <c>.Bind(…)</c> in the same
/// declaration chain. Read from the chain's syntax, gated on the opt-in and
/// the <c>Bind</c> being Flowthru's. The chain is followed into the helpers it
/// calls the way every declaration reader follows them, so an opt-in after a
/// helper whose anchor is already bound is reported too (with no fix: the
/// <c>Bind</c> is in the helper). An anchor built in one statement and opted
/// in another isn't seen here, and still throws when the catalog is built.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OptInAfterBindAnalyzer : DiagnosticAnalyzer
{
  private const string CatalogNamespace = "Flowthru.Data.Catalog";

  /// <summary>
  /// The diagnostic property set when the <c>Bind</c> is in a helper, where
  /// the fix can't move the opt-in.
  /// </summary>
  public const string BindInHelperProperty = "BindInHelper";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.OptInAfterBind);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.InvocationExpression);
  }

  private static void Analyze(SyntaxNodeAnalysisContext context)
  {
    var invocation = (InvocationExpressionSyntax)context.Node;
    if (
      invocation.Expression is not MemberAccessExpressionSyntax access
      || !IsOptIn(access.Name.Identifier.Text)
    )
      return;
    var inHelper = false;
    var label = Label(access.Expression);
    if (BindBelow(access.Expression) is { } bind)
    {
      if (!IsFlowthru(context.SemanticModel, bind, context))
        return;
    }
    else if (
      ItemDeclarationSyntax.Below(
        access.Expression,
        context.ContainingSymbol as INamedTypeSymbol ?? context.ContainingSymbol?.ContainingType,
        context.Compilation,
        context.CancellationToken
      )
      is { ViaHelper: true, Binds.IsEmpty: false } declaration
    )
    {
      inHelper = true;
      label = LabelOf(declaration.Of);
    }
    else
      return;
    if (!IsFlowthru(context.SemanticModel, invocation, context))
      return;

    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.OptInAfterBind,
        Location.Create(
          invocation.SyntaxTree,
          TextSpan.FromBounds(access.Name.SpanStart, invocation.Span.End)
        ),
        inHelper
          ? ImmutableDictionary<string, string?>.Empty.Add(BindInHelperProperty, "true")
          : ImmutableDictionary<string, string?>.Empty,
        label,
        access.Name.Identifier.Text
      )
    );
  }

  /// <summary>
  /// The <c>.Bind(…)</c> call in the chain below <paramref name="receiver"/>,
  /// stopping at <c>Item.Of</c>; <c>null</c> when there is none.
  /// </summary>
  public static InvocationExpressionSyntax? BindBelow(ExpressionSyntax receiver)
  {
    var current = receiver;
    while (
      current is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call
    )
    {
      var name = access.Name.Identifier.Text;
      if (name == "Bind")
        return call;
      if (name == "Of" && IsItem(access.Expression))
        return null;
      current = access.Expression;
    }
    return null;
  }

  /// <summary>Whether <paramref name="name"/> is a capability opt-in's method name.</summary>
  public static bool IsOptIn(string name) => ItemDeclarationSyntax.OptIns.Contains(name);

  /// <summary>Whether <paramref name="expression"/> names Flowthru's <c>Item</c>.</summary>
  public static bool IsItem(ExpressionSyntax expression) =>
    expression
      is IdentifierNameSyntax { Identifier.Text: "Item" }
        or MemberAccessExpressionSyntax { Name.Identifier.Text: "Item" };

  private static bool IsFlowthru(
    SemanticModel model,
    InvocationExpressionSyntax call,
    SyntaxNodeAnalysisContext context
  )
  {
    var info = model.GetSymbolInfo(call, context.CancellationToken);
    var method = (info.Symbol ?? info.CandidateSymbols.FirstOrDefault()) as IMethodSymbol;
    return method?.ContainingNamespace?.ToDisplayString() == CatalogNamespace;
  }

  private static string Label(ExpressionSyntax receiver)
  {
    var current = receiver;
    while (
      current is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call
    )
    {
      if (access.Name.Identifier.Text == "Of" && IsItem(access.Expression))
        return LabelOf(call);
      current = access.Expression;
    }
    return "?";
  }

  private static string LabelOf(InvocationExpressionSyntax of) =>
    of.ArgumentList.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax literal
      ? literal.Token.ValueText
      : "?";
}
