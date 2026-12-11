using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.FUnit.SourceGenerators;

/// <summary>A check label a test names, where, and through which member.</summary>
/// <param name="Label">The label's constant value.</param>
/// <param name="Location">The label argument.</param>
/// <param name="Member">
/// The naming member: an outcome attribute's class name (<c>FailsAttribute</c>)
/// or an <c>ItemReport</c> member (<c>FailedOnly</c>, <c>this[]</c>).
/// </param>
internal sealed record LabelUse(string Label, Location Location, string Member);

/// <summary>
/// One method of an <c>[FUnitItemTests]</c> class, as the item-test
/// analyzers see it: its fixtures, whether it's inline, and the labels it names.
/// </summary>
internal sealed class ItemTestMethod
{
  internal const string FixtureAttributeFullName = "Flowthru.Data.Catalog.FixtureAttribute";
  internal const string InlineAttributeFullName = "Flowthru.Step.Testing.FUnitItemTestAttribute";
  internal const string CheckOutcomeAttributeFullName =
    "Flowthru.Step.Testing.CheckOutcomeAttribute";
  internal const string FailsAttributeFullName = "Flowthru.Step.Testing.FailsAttribute";
  internal const string PassesAttributeFullName = "Flowthru.Step.Testing.PassesAttribute";
  internal const string FailsToLoadAttributeFullName = "Flowthru.Step.Testing.FailsToLoadAttribute";
  internal const string ItemReportFullName = "Flowthru.Data.Quality.ItemReport";

  private ItemTestMethod(
    IMethodSymbol symbol,
    ImmutableArray<AttributeData> fixtures,
    AttributeData? inline,
    AttributeData? failsToLoad,
    ImmutableArray<(AttributeData Attribute, LabelUse Use)> outcomes,
    ImmutableArray<LabelUse> bodyLabels
  )
  {
    Symbol = symbol;
    Fixtures = fixtures;
    Inline = inline;
    FailsToLoad = failsToLoad;
    Outcomes = outcomes;
    BodyLabels = bodyLabels;
  }

  public IMethodSymbol Symbol { get; }

  /// <summary>The fixture attributes (<c>[JsonFixture]</c>, <c>[CsvFixture]</c>, …).</summary>
  public ImmutableArray<AttributeData> Fixtures { get; }

  /// <summary>The <c>[FUnitItemTest]</c> attribute, if the method has one.</summary>
  public AttributeData? Inline { get; }

  /// <summary>The <c>[FailsToLoad]</c> attribute, if the method has one.</summary>
  public AttributeData? FailsToLoad { get; }

  /// <summary>The outcome attributes with a constant label (<c>[Fails]</c>, <c>[Passes]</c>, <c>[Skips]</c>).</summary>
  public ImmutableArray<(AttributeData Attribute, LabelUse Use)> Outcomes { get; }

  /// <summary>Constant labels passed to <c>ItemReport</c> members in the method body.</summary>
  public ImmutableArray<LabelUse> BodyLabels { get; }

  /// <summary>
  /// <c>true</c> when the method evaluates in-memory rows: its report holds
  /// only the declared checks, not the built-in ones.
  /// </summary>
  public bool IsInlineOnly => Inline is not null && Fixtures.IsEmpty;

  /// <summary>The labels this method asserts fail, through <c>[Fails]</c> or the report.</summary>
  public IEnumerable<string> FailedLabels =>
    Outcomes
      .Where(o =>
        Inline is null && o.Attribute.AttributeClass?.ToDisplayString() == FailsAttributeFullName
      )
      .Select(o => o.Use.Label)
      .Concat(BodyLabels.Where(u => u.Member is "Failed" or "FailedOnly").Select(u => u.Label));

  public static ItemTestMethod Read(
    IMethodSymbol method,
    Compilation compilation,
    CancellationToken ct
  )
  {
    var fixtures = ImmutableArray.CreateBuilder<AttributeData>();
    var outcomes = ImmutableArray.CreateBuilder<(AttributeData, LabelUse)>();
    AttributeData? inline = null;
    AttributeData? failsToLoad = null;
    foreach (var attribute in method.GetAttributes())
    {
      if (DerivesFrom(attribute.AttributeClass, FixtureAttributeFullName))
        fixtures.Add(attribute);
      else if (attribute.AttributeClass?.ToDisplayString() == InlineAttributeFullName)
        inline = attribute;
      else if (attribute.AttributeClass?.ToDisplayString() == FailsToLoadAttributeFullName)
        failsToLoad = attribute;
      else if (
        DerivesFrom(attribute.AttributeClass, CheckOutcomeAttributeFullName)
        && attribute.ConstructorArguments.Length > 0
        && attribute.ConstructorArguments[0].Value is string label
      )
        outcomes.Add(
          (
            attribute,
            new LabelUse(label, LabelLocation(attribute, ct), attribute.AttributeClass!.Name)
          )
        );
    }
    return new ItemTestMethod(
      method,
      fixtures.ToImmutable(),
      inline,
      failsToLoad,
      outcomes.ToImmutable(),
      ReadBodyLabels(method, compilation, ct)
    );
  }

  private static ImmutableArray<LabelUse> ReadBodyLabels(
    IMethodSymbol method,
    Compilation compilation,
    CancellationToken ct
  )
  {
    var uses = ImmutableArray.CreateBuilder<LabelUse>();
    foreach (var reference in method.DeclaringSyntaxReferences)
    {
      if (reference.GetSyntax(ct) is not MethodDeclarationSyntax declaration)
        continue;
      SyntaxNode? body = (SyntaxNode?)declaration.Body ?? declaration.ExpressionBody;
      if (body is null)
        continue;
      // A symbol action has no semantic model of its own; the method's tree
      // is the one place its labels can be read.
#pragma warning disable RS1030
      var model = compilation.GetSemanticModel(declaration.SyntaxTree);
#pragma warning restore RS1030
      foreach (var node in body.DescendantNodes())
      {
        var (arguments, symbol) = node switch
        {
          InvocationExpressionSyntax call => (
            call.ArgumentList.Arguments,
            model.GetSymbolInfo(call, ct).Symbol
          ),
          ElementAccessExpressionSyntax access => (
            access.ArgumentList.Arguments,
            model.GetSymbolInfo(access, ct).Symbol
          ),
          _ => (default(SeparatedSyntaxList<ArgumentSyntax>), null),
        };
        if (symbol is null || !IsItemReport(symbol.ContainingType))
          continue;
        var parameters = symbol switch
        {
          IMethodSymbol m => m.Parameters,
          IPropertySymbol p => p.Parameters,
          _ => ImmutableArray<IParameterSymbol>.Empty,
        };
        var labelIndex = -1;
        for (var i = 0; i < parameters.Length && labelIndex < 0; i++)
        {
          if (parameters[i].Name == "label")
            labelIndex = i;
        }
        if (labelIndex < 0)
          continue;
        var argument =
          arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == "label")
          ?? (
            labelIndex < arguments.Count && arguments[labelIndex].NameColon is null
              ? arguments[labelIndex]
              : null
          );
        if (argument is null)
          continue;
        if (
          model.GetConstantValue(argument.Expression, ct)
          is not { HasValue: true, Value: string label }
        )
          continue;
        var member = symbol is IPropertySymbol { IsIndexer: true } ? "this[]" : symbol.Name;
        uses.Add(new LabelUse(label, argument.Expression.GetLocation(), member));
      }
    }
    return uses.ToImmutable();
  }

  private static bool IsItemReport(INamedTypeSymbol? type)
  {
    for (var t = type; t is not null; t = t.BaseType)
    {
      if (
        t.OriginalDefinition.ToDisplayString() is var name
        && (name == ItemReportFullName || name.StartsWith(ItemReportFullName + "<"))
      )
        return true;
    }
    return false;
  }

  private static Location LabelLocation(AttributeData attribute, CancellationToken ct)
  {
    var syntax = attribute.ApplicationSyntaxReference?.GetSyntax(ct) as AttributeSyntax;
    var argument = syntax?.ArgumentList?.Arguments.FirstOrDefault();
    return argument?.Expression.GetLocation() ?? syntax?.GetLocation() ?? Location.None;
  }

  internal static bool DerivesFrom(INamedTypeSymbol? type, string baseName)
  {
    for (var t = type?.BaseType; t is not null; t = t.BaseType)
    {
      if (t.ToDisplayString() == baseName)
        return true;
    }
    return false;
  }
}
