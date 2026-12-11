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
/// the <c>Bind</c> being Flowthru's: an anchor built in one statement and
/// opted in another isn't seen here, and still throws when the catalog is
/// built.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OptInAfterBindAnalyzer : DiagnosticAnalyzer
{
  private const string CatalogNamespace = "Flowthru.Data.Catalog";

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
      || BindBelow(access.Expression) is not { } bind
      || !IsFlowthru(context.SemanticModel, invocation, context)
      || !IsFlowthru(context.SemanticModel, bind, context)
    )
      return;

    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.OptInAfterBind,
        Location.Create(
          invocation.SyntaxTree,
          TextSpan.FromBounds(access.Name.SpanStart, invocation.Span.End)
        ),
        Label(access.Expression),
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
        return
          call.ArgumentList.Arguments.FirstOrDefault()?.Expression
            is LiteralExpressionSyntax literal
          ? literal.Token.ValueText
          : "?";
      current = access.Expression;
    }
    return "?";
  }
}
