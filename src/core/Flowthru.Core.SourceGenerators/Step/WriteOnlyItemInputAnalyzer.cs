using System.Collections.Concurrent;
using System.Collections.Immutable;
using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Step;

/// <summary>
/// FT1415: a <c>FlowBuilder.AddStep</c> call passes, as one of its
/// <c>inputs:</c>, a catalog item whose declaration is <c>.WriteOnly()</c>
/// (or a <c>.AsStream()</c> or <c>.InPlace()</c> view of one). The mirror of
/// FT1102, which reports a read-only item passed as an output.
/// </summary>
/// <remarks>
/// The declaration is read from source in this compilation, or from the
/// <c>DeclaredCapabilitiesAttribute</c> Flowthru generates on a catalog in
/// another project. A declaration it can't read is left to hermetic
/// pre-flight (FT3010).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WriteOnlyItemInputAnalyzer : DiagnosticAnalyzer
{
  private const string InputsParameterName = "inputs";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.WriteOnlyItemInInputPosition);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var exported = new ConcurrentDictionary<
        IAssemblySymbol,
        ImmutableDictionary<(string Catalog, string Property), ImmutableArray<string>>
      >(SymbolEqualityComparer.Default);
      start.RegisterSyntaxNodeAction(
        ctx => Analyze(ctx, exported),
        SyntaxKind.InvocationExpression
      );
    });
  }

  private static void Analyze(
    SyntaxNodeAnalysisContext context,
    ConcurrentDictionary<
      IAssemblySymbol,
      ImmutableDictionary<(string Catalog, string Property), ImmutableArray<string>>
    > exported
  )
  {
    var invocation = (InvocationExpressionSyntax)context.Node;
    if (
      StepItemArguments.AddStep(context.SemanticModel, invocation, context.CancellationToken)
        is not { } method
      || StepItemArguments.Argument(invocation, method, InputsParameterName) is not { } inputs
    )
      return;

    foreach (var expression in StepItemArguments.Leaves(inputs.Expression))
    {
      if (
        !StepItemArguments.Declares(
          context.SemanticModel,
          expression,
          ItemDeclarationSyntax.WriteOnly,
          exported,
          context.CancellationToken
        )
      )
        continue;
      context.ReportDiagnostic(
        Diagnostic.Create(
          CatalogDiagnostics.WriteOnlyItemInInputPosition,
          expression.GetLocation(),
          Name(expression)
        )
      );
    }
  }

  private static string Name(ExpressionSyntax expression) =>
    expression switch
    {
      InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax view } => Name(
        view.Expression
      ),
      MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
      IdentifierNameSyntax identifier => identifier.Identifier.Text,
      _ => expression.ToString(),
    };
}
