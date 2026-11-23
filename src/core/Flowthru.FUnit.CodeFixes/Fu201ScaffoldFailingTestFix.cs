using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Flowthru.FUnit.SourceGenerators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.FUnit.CodeFixes;

/// <summary>
/// Code fix for FU201: adds a test to the item's test class that declares
/// the untested check fails, against a JSON fixture named after the check.
/// The fixture file is the author's to write.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Fu201ScaffoldFailingTestFix)), Shared]
public sealed class Fu201ScaffoldFailingTestFix : CodeFixProvider
{
  private const string ItemTestsAttributeFullName = "Flowthru.Step.Testing.FUnitItemTestsAttribute";

  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("FU201");

  /// <inheritdoc/>
  public override FixAllProvider? GetFixAllProvider() => null;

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
      root is null
      || model is null
      || !diagnostic.Properties.TryGetValue(ItemTestAnalyzer.ItemNameProperty, out var itemName)
      || itemName is null
    )
      return;
    if (
      root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
      is not ExpressionSyntax labelExpression
    )
      return;
    if (
      model.GetConstantValue(labelExpression, context.CancellationToken).Value is not string label
    )
      return;
    var catalog = labelExpression.FirstAncestorOrSelf<TypeDeclarationSyntax>();
    if (
      catalog is null
      || model.GetDeclaredSymbol(catalog, context.CancellationToken) is not INamedTypeSymbol symbol
    )
      return;
    var testClass = symbol
      .GetTypeMembers()
      .FirstOrDefault(t =>
        t.GetAttributes()
          .Any(a =>
            a.AttributeClass?.ToDisplayString() == ItemTestsAttributeFullName
            && a.ConstructorArguments.Length > 0
            && a.ConstructorArguments[0].Value as string == itemName
          )
      );
    var reference = testClass?.DeclaringSyntaxReferences.FirstOrDefault();
    if (reference is null)
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Add a test that fails this check",
        createChangedSolution: ct =>
          AddTestAsync(
            context.Document.Project.Solution,
            reference,
            itemName,
            label,
            labelExpression.ToString(),
            ct
          ),
        equivalenceKey: nameof(Fu201ScaffoldFailingTestFix)
      ),
      diagnostic
    );
  }

  private static async Task<Solution> AddTestAsync(
    Solution solution,
    SyntaxReference testClassReference,
    string itemName,
    string label,
    string labelExpression,
    CancellationToken ct
  )
  {
    var document = solution.GetDocument(testClassReference.SyntaxTree);
    if (document is null)
      return solution;
    var root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
    if (root?.FindNode(testClassReference.Span) is not ClassDeclarationSyntax testClass)
      return solution;

    var indentation = testClass.Members.FirstOrDefault() is { } first
      ? Indentation(first)
      : Indentation(testClass) + "  ";
    var fixture = $"Fixtures/{Snake(itemName)}_{Snake(label)}.json";
    var name = $"{Pascal(label)}_Fails";
    var member = SyntaxFactory.ParseMemberDeclaration(
      (testClass.Members.Count > 0 ? "\n" : "")
        + $"{indentation}// TODO: write rows that break this check, and only this one, to the fixture.\n"
        + $"{indentation}[JsonFixture(\"{fixture}\")]\n"
        + $"{indentation}[Fails(label: {labelExpression})]\n"
        + $"{indentation}public void {name}() {{ }}\n"
    )!;
    return solution.WithDocumentSyntaxRoot(
      document.Id,
      root.ReplaceNode(testClass, testClass.AddMembers(member))
    );
  }

  private static string Indentation(SyntaxNode node) =>
    string.Concat(
      node.GetLeadingTrivia()
        .Reverse()
        .TakeWhile(t => t.IsKind(SyntaxKind.WhitespaceTrivia))
        .Select(t => t.ToString())
    );

  private static string[] Words(string text) =>
    new string(text.Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()).Split(
      new[] { ' ' },
      System.StringSplitOptions.RemoveEmptyEntries
    );

  private static string Snake(string text)
  {
    // CompanyRatings -> company_ratings; "ids should be unique" -> ids_should_be_unique
    var sb = new StringBuilder();
    foreach (var word in Words(text))
    {
      for (var i = 0; i < word.Length; i++)
      {
        if (char.IsUpper(word[i]) && i > 0)
          sb.Append('_');
        sb.Append(char.ToLowerInvariant(word[i]));
      }
      sb.Append('_');
    }
    return sb.ToString().TrimEnd('_');
  }

  private static string Pascal(string text)
  {
    var name = string.Concat(Words(text).Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
    return name.Length > 0 && char.IsDigit(name[0]) ? "_" + name : name;
  }
}
