using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Flowthru.FUnit.SourceGenerators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.FUnit.CodeFixes;

/// <summary>
/// Code fix for FU206: drops the parameters FUnit can't pass to a fixture
/// test. The first by-value <c>ItemReport</c> parameter stays, so the test
/// still receives the fixture's report; every other parameter goes.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Fu206FixTestSignatureFix)), Shared]
public sealed class Fu206FixTestSignatureFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(ItemTestAnalyzer.Fu206.Id);

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var model = await context
      .Document.GetSemanticModelAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var diagnostic = context.Diagnostics.First();
    if (
      model is null
      || root?.FindToken(diagnostic.Location.SourceSpan.Start).Parent
        is not MethodDeclarationSyntax method
    )
      return;

    var report = method.ParameterList.Parameters.FirstOrDefault(p =>
      p.Modifiers.Count == 0
      && p.Type is not null
      && model.GetTypeInfo(p.Type, context.CancellationToken).Type is { } type
      && ItemTestAnalyzer.IsReportParameter(type)
    );
    var parameters = report is null
      ? SyntaxFactory.SeparatedList<ParameterSyntax>()
      : SyntaxFactory.SingletonSeparatedList(report.WithoutTrivia());

    context.RegisterCodeFix(
      CodeAction.Create(
        title: report is null
          ? "Remove the parameters FUnit can't pass"
          : "Keep only the ItemReport parameter",
        createChangedDocument: _ =>
          Task.FromResult(
            context.Document.WithSyntaxRoot(
              root.ReplaceNode(
                method.ParameterList,
                method.ParameterList.WithParameters(parameters)
              )
            )
          ),
        equivalenceKey: nameof(Fu206FixTestSignatureFix)
      ),
      diagnostic
    );
  }
}
