using System.Collections.Generic;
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
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1406: rewrite an item label into a configuration key
/// segment, <c>"Raw:Companies"</c> → <c>"Raw.Companies"</c> (section
/// separators become '.', surrounding whitespace goes).
/// </summary>
/// <remarks>
/// A label built from constants (<c>Prefix + "Companies"</c>,
/// <c>$"{Prefix}:Companies"</c>) has its separators repaired where they are
/// written: in the string pieces of the label and of the constants it reads,
/// so the constant stays shared. A constant is only rewritten when every use
/// of it is an item label (directly, or through another such constant): one
/// shared with anything else may be a real configuration path, so the label
/// is replaced with the repaired literal instead. So is a label the piecewise
/// repair doesn't make valid (a separator split across pieces, surrounding
/// whitespace). One with nothing valid left gets no fix.
/// </remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1406RepairItemLabelFix)), Shared]
public sealed class Ft1406RepairItemLabelFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.ItemLabelNotConfigurationKey.Id);

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var document = context.Document;
    var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
    var model = await document
      .GetSemanticModelAsync(context.CancellationToken)
      .ConfigureAwait(false);
    if (root is null || model is null)
      return;

    var diagnostic = context.Diagnostics.First();
    if (
      root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
        .AncestorsAndSelf()
        .OfType<ArgumentSyntax>()
        .FirstOrDefault()
        ?.Expression
        is not { } label
      || model.GetConstantValue(label, context.CancellationToken)
        is not { HasValue: true, Value: string text }
      || ItemLabelConfigurationKeyAnalyzer.Repair(text) is not { } repaired
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: $"Use the label \"{repaired}\"",
        createChangedSolution: ct =>
          label is LiteralExpressionSyntax
            ? Task.FromResult(Inline(document, root, label, repaired))
            : RepairPiecesAsync(document, root, model, label, repaired, ct),
        equivalenceKey: nameof(Ft1406RepairItemLabelFix)
      ),
      diagnostic
    );
  }

  /// <summary>The solution with <paramref name="label"/> replaced by the repaired literal.</summary>
  private static Solution Inline(
    Document document,
    SyntaxNode root,
    ExpressionSyntax label,
    string repaired
  ) =>
    document
      .WithSyntaxRoot(
        root.ReplaceNode(
          label,
          SyntaxFactory
            .LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(repaired))
            .WithTriviaFrom(label)
        )
      )
      .Project.Solution;

  /// <summary>
  /// Repairs the separators in every string piece the label folds from, in
  /// the label and in the source constants it reads; falls back to
  /// <see cref="Inline"/> when the result still isn't a valid label.
  /// </summary>
  private static async Task<Solution> RepairPiecesAsync(
    Document document,
    SyntaxNode root,
    SemanticModel model,
    ExpressionSyntax label,
    string repaired,
    CancellationToken ct
  )
  {
    var solution = document.Project.Solution;
    var pieces = new Dictionary<SyntaxTree, List<SyntaxNode>>();
    var constants = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
    Collect(label, model, pieces, constants, ct);
    if (
      pieces.Count == 0
      || !await OnlyLabelsUseAsync(solution, constants, ct).ConfigureAwait(false)
    )
      return Inline(document, root, label, repaired);

    var marker = new SyntaxAnnotation();
    if (!pieces.ContainsKey(label.SyntaxTree))
      pieces[label.SyntaxTree] = [];
    var changed = solution;
    foreach (var pair in pieces)
    {
      if (solution.GetDocumentId(pair.Key) is not { } id)
        return Inline(document, root, label, repaired);
      var treeRoot = await pair.Key.GetRootAsync(ct).ConfigureAwait(false);
      var nodes = pair.Value.ToList();
      if (pair.Key == label.SyntaxTree)
        nodes.Add(label);
      var rewritten = treeRoot.ReplaceNodes(
        nodes,
        (original, current) =>
        {
          var repairedNode = RepairPiece(current);
          return original == label ? repairedNode.WithAdditionalAnnotations(marker) : repairedNode;
        }
      );
      changed = changed.WithDocumentSyntaxRoot(id, rewritten);
    }

    var changedDocument = changed.GetDocument(document.Id);
    var changedRoot = changedDocument is null
      ? null
      : await changedDocument.GetSyntaxRootAsync(ct).ConfigureAwait(false);
    var changedModel = changedDocument is null
      ? null
      : await changedDocument.GetSemanticModelAsync(ct).ConfigureAwait(false);
    var changedLabel = changedRoot?.GetAnnotatedNodes(marker).FirstOrDefault();
    if (
      changedLabel is not null
      && changedModel?.GetConstantValue(changedLabel, ct) is { HasValue: true, Value: string now }
      && ItemLabelConfigurationKeyAnalyzer.Problem(now) is null
    )
      return changed;
    return Inline(document, root, label, repaired);
  }

  /// <summary>
  /// The string pieces under <paramref name="expression"/> that hold a
  /// section separator, following constants declared in source.
  /// </summary>
  private static void Collect(
    ExpressionSyntax expression,
    SemanticModel model,
    Dictionary<SyntaxTree, List<SyntaxNode>> pieces,
    HashSet<ISymbol> visited,
    CancellationToken ct
  )
  {
    foreach (var node in expression.DescendantNodesAndSelf())
    {
      switch (node)
      {
        case LiteralExpressionSyntax literal
          when literal.IsKind(SyntaxKind.StringLiteralExpression)
            && HasSeparator(literal.Token.ValueText):
        case InterpolatedStringTextSyntax text when HasSeparator(text.TextToken.ValueText):
          Add(pieces, node);
          break;
        case IdentifierNameSyntax identifier:
          var symbol = model.GetSymbolInfo(identifier, ct).Symbol;
          if (
            symbol is IFieldSymbol { IsConst: true } or ILocalSymbol { IsConst: true }
            && visited.Add(symbol)
          )
          {
            foreach (var reference in symbol.DeclaringSyntaxReferences)
            {
              if (
                reference.GetSyntax(ct) is VariableDeclaratorSyntax { Initializer.Value: { } value }
              )
                Collect(
                  value,
                  model.Compilation.GetSemanticModel(value.SyntaxTree),
                  pieces,
                  visited,
                  ct
                );
            }
          }
          break;
      }
    }
  }

  /// <summary>
  /// Whether every reference to each of <paramref name="constants"/> folds
  /// into an item label, either directly or through the initializer of
  /// another constant in the set.
  /// </summary>
  private static async Task<bool> OnlyLabelsUseAsync(
    Solution solution,
    HashSet<ISymbol> constants,
    CancellationToken ct
  )
  {
    foreach (var constant in constants)
    {
      var references = await SymbolFinder
        .FindReferencesAsync(constant, solution, ct)
        .ConfigureAwait(false);
      foreach (var location in references.SelectMany(r => r.Locations))
      {
        if (location.Document is not { } referencing)
          return false;
        var treeRoot = await referencing.GetSyntaxRootAsync(ct).ConfigureAwait(false);
        var model = await referencing.GetSemanticModelAsync(ct).ConfigureAwait(false);
        if (
          treeRoot is null
          || model is null
          || !FoldsIntoLabel(treeRoot.FindNode(location.Location.SourceSpan), model, constants, ct)
        )
          return false;
      }
    }
    return true;
  }

  /// <summary>
  /// Whether the constant read at <paramref name="reference"/> only feeds an
  /// item label argument or the initializer of one of <paramref name="constants"/>,
  /// through nothing but concatenation, interpolation and parentheses.
  /// </summary>
  private static bool FoldsIntoLabel(
    SyntaxNode reference,
    SemanticModel model,
    HashSet<ISymbol> constants,
    CancellationToken ct
  )
  {
    for (var node = reference.Parent; node is not null; node = node.Parent)
    {
      switch (node)
      {
        case BinaryExpressionSyntax
        or ParenthesizedExpressionSyntax
        or InterpolationSyntax
        or InterpolatedStringExpressionSyntax
        or EqualsValueClauseSyntax:
          continue;
        case ArgumentSyntax argument:
          return model.GetOperation(argument, ct)
              is IArgumentOperation
              {
                Parameter.Name: "label",
                Parent: IInvocationOperation invocation
              }
            && ItemLabelConfigurationKeyAnalyzer.IsItemDeclaration(invocation.TargetMethod);
        case VariableDeclaratorSyntax declarator:
          return model.GetDeclaredSymbol(declarator, ct) is { } declared
            && constants.Contains(declared);
        default:
          return false;
      }
    }
    return false;
  }

  private static void Add(Dictionary<SyntaxTree, List<SyntaxNode>> pieces, SyntaxNode node)
  {
    if (!pieces.TryGetValue(node.SyntaxTree, out var list))
      pieces[node.SyntaxTree] = list = [];
    list.Add(node);
  }

  private static bool HasSeparator(string text) =>
    text.IndexOf(':') >= 0 || text.IndexOf("__", System.StringComparison.Ordinal) >= 0;

  private static string Separate(string text) => text.Replace("__", ".").Replace(':', '.');

  /// <summary><paramref name="node"/> with its separators replaced, when it is a string piece.</summary>
  private static SyntaxNode RepairPiece(SyntaxNode node) =>
    node switch
    {
      LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) =>
        literal.WithToken(
          SyntaxFactory.Literal(
            literal.Token.LeadingTrivia,
            Separate(literal.Token.Text),
            Separate(literal.Token.ValueText),
            literal.Token.TrailingTrivia
          )
        ),
      InterpolatedStringTextSyntax text => text.WithTextToken(
        SyntaxFactory.Token(
          text.TextToken.LeadingTrivia,
          SyntaxKind.InterpolatedStringTextToken,
          Separate(text.TextToken.Text),
          Separate(text.TextToken.ValueText),
          text.TextToken.TrailingTrivia
        )
      ),
      _ => node,
    };
}
