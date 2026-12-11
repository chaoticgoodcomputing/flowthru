using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Flowthru.CodeFixes;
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
  public override FixAllProvider GetFixAllProvider() => new ScaffoldAll();

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var diagnostic = context.Diagnostics.First();
    if (
      await PlanAsync(context.Document, diagnostic, context.CancellationToken).ConfigureAwait(false)
      is not { } plan
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: Title,
        createChangedSolution: ct =>
          AddTestsAsync(context.Document.Project.Solution, new[] { plan }, ct),
        equivalenceKey: nameof(Fu201ScaffoldFailingTestFix)
      ),
      diagnostic
    );
  }

  private const string Title = "Add a test that fails this check";

  // The test to add for one FU201: its item's test class, and the check it fails.
  private sealed class Plan(
    SyntaxReference testClass,
    string itemName,
    string label,
    string labelExpression
  )
  {
    public SyntaxReference TestClass { get; } = testClass;
    public string ItemName { get; } = itemName;
    public string Label { get; } = label;
    public string LabelExpression { get; } = labelExpression;
  }

  private static async Task<Plan?> PlanAsync(
    Document document,
    Diagnostic diagnostic,
    CancellationToken ct
  )
  {
    var root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
    var model = await document.GetSemanticModelAsync(ct).ConfigureAwait(false);
    if (
      root is null
      || model is null
      || !diagnostic.Properties.TryGetValue(ItemTestAnalyzer.ItemNameProperty, out var itemName)
      || itemName is null
    )
      return null;
    if (
      root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
      is not ExpressionSyntax labelExpression
    )
      return null;
    if (model.GetConstantValue(labelExpression, ct).Value is not string label)
      return null;
    var catalog = labelExpression.FirstAncestorOrSelf<TypeDeclarationSyntax>();
    if (catalog is null || model.GetDeclaredSymbol(catalog, ct) is not INamedTypeSymbol symbol)
      return null;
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
    return testClass?.DeclaringSyntaxReferences.FirstOrDefault() is { } reference
      ? new Plan(reference, itemName, label, labelExpression.ToString())
      : null;
  }

  private static async Task<Solution> AddTestsAsync(
    Solution solution,
    IEnumerable<Plan> plans,
    CancellationToken ct
  )
  {
    foreach (var byTree in plans.GroupBy(p => p.TestClass.SyntaxTree))
    {
      var document = solution.GetDocument(byTree.Key);
      if (
        document is null
        || await document.GetSyntaxRootAsync(ct).ConfigureAwait(false) is not { } root
      )
        continue;
      var byClass = byTree
        .Select(p => (Class: root.FindNode(p.TestClass.Span) as ClassDeclarationSyntax, Plan: p))
        .Where(p => p.Class is not null)
        .GroupBy(p => p.Class!, p => p.Plan)
        .ToDictionary(g => g.Key, g => g.ToList());
      if (byClass.Count == 0)
        continue;
      root = root.ReplaceNodes(
        byClass.Keys,
        (original, rewritten) => rewritten.AddMembers(Tests(original, byClass[original]))
      );
      solution = solution.WithDocumentSyntaxRoot(document.Id, root);
    }
    return solution;
  }

  private static MemberDeclarationSyntax[] Tests(
    ClassDeclarationSyntax testClass,
    IEnumerable<Plan> plans
  )
  {
    var indentation = testClass.Members.FirstOrDefault() is { } first
      ? Indentation(first)
      : Indentation(testClass) + "  ";
    var names = new HashSet<string>();
    var members = new List<MemberDeclarationSyntax>();
    foreach (var plan in plans)
    {
      var name = $"{Pascal(plan.Label)}_Fails";
      if (!names.Add(name))
        continue;
      var fixture = $"Fixtures/{Snake(plan.ItemName)}_{Snake(plan.Label)}.json";
      members.Add(
        SyntaxFactory.ParseMemberDeclaration(
          (testClass.Members.Count > 0 || members.Count > 0 ? "\n" : "")
            + $"{indentation}// TODO: write rows that break this check, and only this one, to the fixture.\n"
            + $"{indentation}[JsonFixture(\"{fixture}\")]\n"
            + $"{indentation}[Fails(label: {plan.LabelExpression})]\n"
            + $"{indentation}public void {name}() {{ }}\n"
        )!
      );
    }
    return members.ToArray();
  }

  // Fix All plans every FU201 in scope, then adds each test class's tests in
  // one edit: a test class may sit in another document than its checks.
  private sealed class ScaffoldAll : FixAllProvider
  {
    public override IEnumerable<FixAllScope> GetSupportedFixAllScopes() => FixAllDiagnostics.Scopes;

    public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext) =>
      Task.FromResult<CodeAction?>(
        CodeAction.Create(
          Title,
          async ct =>
          {
            var plans = new List<Plan>();
            foreach (
              var (document, diagnostic) in await FixAllDiagnostics
                .InScopeAsync(fixAllContext)
                .ConfigureAwait(false)
            )
            {
              if (await PlanAsync(document, diagnostic, ct).ConfigureAwait(false) is { } plan)
                plans.Add(plan);
            }
            return await AddTestsAsync(fixAllContext.Solution, plans, ct).ConfigureAwait(false);
          },
          nameof(Fu201ScaffoldFailingTestFix)
        )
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
