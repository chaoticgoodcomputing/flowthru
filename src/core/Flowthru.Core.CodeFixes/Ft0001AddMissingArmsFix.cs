using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Flowthru.Core.SourceGenerators.Algebra;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Simplification;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT0001: add an arm for every case a switch over a closed sum
/// leaves unhandled, each throwing <see cref="System.NotImplementedException"/>
/// until the developer writes it. The arms go before a <c>_</c> arm, where
/// they are reachable, and otherwise at the end. FT0001 reports each missing
/// case separately at the same <c>switch</c> keyword, so one fix handles them
/// all.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft0001AddMissingArmsFix)), Shared]
public sealed class Ft0001AddMissingArmsFix : CodeFixProvider
{
  private const string Title = "Add missing arms";

  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(ClosedSumExhaustivenessAnalyzer.Ft0001.Id);

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() =>
    FixAllProvider.Create(
      async (fixAllContext, document, diagnostics) =>
      {
        var root = await document
          .GetSyntaxRootAsync(fixAllContext.CancellationToken)
          .ConfigureAwait(false);
        if (root is null)
          return null;
        var switches = diagnostics
          .Select(d => SwitchAt(root, d))
          .OfType<SwitchExpressionSyntax>()
          .Distinct()
          .ToList();
        return await AddMissingArmsAsync(document, switches, fixAllContext.CancellationToken)
          .ConfigureAwait(false);
      }
    );

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    if (root is null || SwitchAt(root, context.Diagnostics.First()) is not { } switchExpression)
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: Title,
        createChangedDocument: ct => AddMissingArmsAsync(context.Document, [switchExpression], ct),
        equivalenceKey: nameof(Ft0001AddMissingArmsFix)
      ),
      context.Diagnostics
    );
  }

  private static SwitchExpressionSyntax? SwitchAt(SyntaxNode root, Diagnostic diagnostic) =>
    root.FindToken(diagnostic.Location.SourceSpan.Start).Parent as SwitchExpressionSyntax;

  private static async Task<Document> AddMissingArmsAsync(
    Document document,
    IReadOnlyList<SwitchExpressionSyntax> switches,
    CancellationToken cancellationToken
  )
  {
    var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
    var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
    if (root is null || model is null)
      return document;

    var generator = SyntaxGenerator.GetGenerator(document);
    var replacements = new Dictionary<SyntaxNode, SyntaxNode>();
    foreach (var switchExpression in switches)
    {
      if (
        model.GetOperation(switchExpression, cancellationToken)
          is not ISwitchExpressionOperation operation
        || operation.Value.Type is not INamedTypeSymbol governingType
        || ClosedSum.Analyze(operation) is not { Missing.Count: > 0 } coverage
      )
        continue;

      var newArms = coverage.Missing.Select(c => MissingArm(generator, governingType, c));
      replacements[switchExpression] = switchExpression
        .WithArms(InsertArms(switchExpression.Arms, newArms))
        .WithAdditionalAnnotations(Formatter.Annotation);
    }

    var changed = document.WithSyntaxRoot(
      root.ReplaceNodes(replacements.Keys, (original, _) => replacements[original])
    );
    changed = await Simplifier
      .ReduceAsync(changed, Simplifier.Annotation, cancellationToken: cancellationToken)
      .ConfigureAwait(false);
    changed = await Formatter
      .FormatAsync(changed, Formatter.Annotation, cancellationToken: cancellationToken)
      .ConfigureAwait(false);
    // Reparse, so the arms have the tree the parser gives the same text
    // (a simplified generic case name is a member access, not a qualified name).
    var text = await changed.GetTextAsync(cancellationToken).ConfigureAwait(false);
    return document.WithText(text);
  }

  /// <summary>
  /// Insert <paramref name="newArms"/> before the first unguarded <c>_</c>
  /// arm, or at the end, each followed by a comma. Appending after a last
  /// arm without a trailing comma gives it one.
  /// </summary>
  private static SeparatedSyntaxList<SwitchExpressionArmSyntax> InsertArms(
    SeparatedSyntaxList<SwitchExpressionArmSyntax> arms,
    IEnumerable<SwitchExpressionArmSyntax> newArms
  )
  {
    var items = arms.GetWithSeparators().ToList();
    var discard = arms.IndexOf(a => a.Pattern is DiscardPatternSyntax && a.WhenClause is null);
    int insertAt;
    if (discard >= 0)
    {
      insertAt = 2 * discard;
    }
    else
    {
      if (arms.Count > arms.SeparatorCount)
        items.Add(SyntaxFactory.Token(SyntaxKind.CommaToken));
      insertAt = items.Count;
    }
    items.InsertRange(
      insertAt,
      newArms.SelectMany(arm =>
        new SyntaxNodeOrToken[] { arm, SyntaxFactory.Token(SyntaxKind.CommaToken) }
      )
    );
    return SyntaxFactory.SeparatedList<SwitchExpressionArmSyntax>(items);
  }

  /// <summary>
  /// <c>Case =&gt; throw new System.NotImplementedException()</c>, the case
  /// taken from the constructed governing type so a generic sum's arm reads
  /// <c>Result&lt;int&gt;.Failure</c>. Names are written fully qualified and
  /// simplified against the document's usings, including <c>using static</c>.
  /// </summary>
  private static SwitchExpressionArmSyntax MissingArm(
    SyntaxGenerator generator,
    INamedTypeSymbol governingType,
    INamedTypeSymbol caseDefinition
  )
  {
    var caseType =
      governingType
        .GetTypeMembers(caseDefinition.Name, caseDefinition.Arity)
        .FirstOrDefault(t =>
          SymbolEqualityComparer.Default.Equals(t.OriginalDefinition, caseDefinition)
        ) ?? caseDefinition;
    var notImplemented = SyntaxFactory.ParseTypeName("global::System.NotImplementedException");
    return SyntaxFactory.SwitchExpressionArm(
      // A bare type name in an arm parses as a constant pattern and binds
      // as a type pattern; build the same tree the parser would.
      SyntaxFactory.ConstantPattern(
        ((ExpressionSyntax)generator.TypeExpression(caseType)).WithAdditionalAnnotations(
          Simplifier.Annotation
        )
      ),
      SyntaxFactory.ThrowExpression(
        SyntaxFactory.ObjectCreationExpression(
          notImplemented.WithAdditionalAnnotations(Simplifier.Annotation),
          SyntaxFactory.ArgumentList(),
          initializer: null
        )
      )
    );
  }
}
