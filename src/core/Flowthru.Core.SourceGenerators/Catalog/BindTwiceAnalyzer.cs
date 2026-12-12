using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1426: a <c>.Bind(…)</c> called on an item declaration chain that is
/// already bound. Read from the chain's syntax the way FT1417 reads it, gated
/// on both calls being Flowthru's, and followed into the helpers the chain
/// calls. An anchor bound in one statement and bound again in another isn't
/// seen here, and still throws when the catalog is built.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BindTwiceAnalyzer : DiagnosticAnalyzer
{
  private const string CatalogNamespace = "Flowthru.Data.Catalog";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.BindTwice);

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
      || access.Name.Identifier.Text != "Bind"
    )
      return;
    if (OptInAfterBindAnalyzer.BindBelow(access.Expression) is { } earlier)
    {
      if (!IsFlowthru(context.SemanticModel, earlier, context))
        return;
    }
    else if (
      ItemDeclarationSyntax.Below(
        access.Expression,
        context.ContainingSymbol as INamedTypeSymbol ?? context.ContainingSymbol?.ContainingType,
        context.Compilation,
        context.CancellationToken
      )
      is not { ViaHelper: true, Binds.IsEmpty: false }
    )
      return;
    if (!IsFlowthru(context.SemanticModel, invocation, context))
      return;

    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.BindTwice,
        Location.Create(
          invocation.SyntaxTree,
          TextSpan.FromBounds(access.Name.SpanStart, invocation.Span.End)
        ),
        Label(access.Expression)
      )
    );
  }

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
      if (access.Name.Identifier.Text == "Of" && OptInAfterBindAnalyzer.IsItem(access.Expression))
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
