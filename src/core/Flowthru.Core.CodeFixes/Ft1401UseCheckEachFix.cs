using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1401: a row item's single-value
/// <c>.Check(condition: rows =&gt; rows.All(predicate), …)</c> says "every row
/// should satisfy <c>predicate</c>", which is exactly
/// <c>.CheckEach(condition: predicate, …)</c>. Other conditions have no
/// mechanical rewrite into the metric builder, so they get no fix.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1401UseCheckEachFix)), Shared]
public sealed class Ft1401UseCheckEachFix : CodeFixProvider
{
  private const string CheckEachMethodName = "CheckEach";
  private const string ConditionParameterName = "condition";

  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.RowItemValueCheck.Id);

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
    if (root is null || model is null)
    {
      return;
    }

    var diagnostic = context.Diagnostics.First();
    var invocation = root.FindNode(diagnostic.Location.SourceSpan)
      .AncestorsAndSelf()
      .OfType<InvocationExpressionSyntax>()
      .FirstOrDefault();
    if (
      invocation?.Expression is not MemberAccessExpressionSyntax member
      || ConditionArgument(invocation) is not { } condition
      || RowPredicate(condition.Expression, model, context.CancellationToken) is not { } predicate
    )
    {
      return;
    }

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Check each row with .CheckEach",
        createChangedDocument: _ =>
        {
          var rewritten = invocation.ReplaceNodes(
            new SyntaxNode[] { member.Name, condition.Expression },
            (original, _) =>
              original == member.Name
                ? SyntaxFactory.IdentifierName(CheckEachMethodName).WithTriviaFrom(member.Name)
                : predicate.WithTriviaFrom(condition.Expression)
          );
          return Task.FromResult(
            context.Document.WithSyntaxRoot(root.ReplaceNode(invocation, rewritten))
          );
        },
        equivalenceKey: nameof(Ft1401UseCheckEachFix)
      ),
      diagnostic
    );
  }

  private static ArgumentSyntax? ConditionArgument(InvocationExpressionSyntax invocation)
  {
    var arguments = invocation.ArgumentList.Arguments;
    return arguments.FirstOrDefault(a =>
        a.NameColon?.Name.Identifier.Text == ConditionParameterName
      ) ?? arguments.FirstOrDefault(a => a.NameColon is null);
  }

  /// <summary>
  /// For <c>rows =&gt; rows.All(predicate)</c> with LINQ's <c>All</c>, the
  /// predicate; otherwise <c>null</c>. The predicate must not mention
  /// <c>rows</c>, which won't exist once the lambda is gone.
  /// </summary>
  private static ExpressionSyntax? RowPredicate(
    ExpressionSyntax condition,
    SemanticModel model,
    CancellationToken cancellationToken
  )
  {
    var (parameter, body) = condition switch
    {
      SimpleLambdaExpressionSyntax simple => (simple.Parameter.Identifier.Text, simple.Body),
      ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized => (
        parenthesized.ParameterList.Parameters[0].Identifier.Text,
        parenthesized.Body
      ),
      _ => (null, null),
    };
    if (
      parameter is null
      || body
        is not InvocationExpressionSyntax
        {
          Expression: MemberAccessExpressionSyntax
          {
            Expression: IdentifierNameSyntax receiver,
            Name.Identifier.Text: "All",
          },
          ArgumentList.Arguments.Count: 1,
        } all
      || receiver.Identifier.Text != parameter
    )
    {
      return null;
    }

    var predicate = all.ArgumentList.Arguments[0].Expression;
    if (
      predicate
        .DescendantNodesAndSelf()
        .OfType<IdentifierNameSyntax>()
        .Any(id => id.Identifier.Text == parameter)
    )
    {
      return null;
    }

    return
      model.GetSymbolInfo(all, cancellationToken).Symbol
        is IMethodSymbol { ContainingType: { Name: "Enumerable" } enumerable }
      && enumerable.ContainingNamespace.ToDisplayString() == "System.Linq"
      ? predicate
      : null;
  }
}
