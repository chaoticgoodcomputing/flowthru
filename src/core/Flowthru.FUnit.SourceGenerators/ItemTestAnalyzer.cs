using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Flowthru.Data.Quality;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.FUnit.SourceGenerators;

/// <summary>
/// Build-time checks on FUnit item tests:
/// <list type="bullet">
///   <item><c>FU200</c>: a test names a check label the item doesn't have.</item>
///   <item><c>FU201</c>: an item has tests, but none of them fails one of its checks.</item>
///   <item><c>FU202</c>: a fixture's format can't hold the item, by the rule its
///     fixture attribute declares with <c>[FixtureHolds]</c>.</item>
///   <item><c>FU203</c>: a method looks like a test but has neither a fixture
///     nor <c>[FUnitItemTest]</c>, so it never runs.</item>
///   <item><c>FU204</c>: an <c>[FUnitItemTest]</c> method has fixtures, which are ignored.</item>
///   <item><c>FU205</c>: an <c>[FUnitItemTest]</c> method has outcome attributes or
///     <c>[FailsToLoad]</c>, which are ignored.</item>
///   <item><c>FU206</c>: a fixture test takes parameters other than one <c>ItemReport&lt;TRow&gt;</c>.</item>
///   <item><c>FU207</c>: a <c>[FailsToLoad]</c> test declares <c>[Fails]</c> or <c>[Passes]</c>
///     for a declared check, which never runs when the fixture doesn't load.</item>
/// </list>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ItemTestAnalyzer : DiagnosticAnalyzer
{
  internal const string ItemTestsAttributeFullName =
    "Flowthru.Step.Testing.FUnitItemTestsAttribute";
  internal const string BuiltinChecksFullName = "Flowthru.Data.Quality.BuiltinChecks";

  /// <summary>Diagnostic property: the label FU200's code fix replaces an unknown one with.</summary>
  public const string SuggestionProperty = "Suggestion";

  /// <summary>Diagnostic property: present when a <c>[JsonFixture]</c> could hold the item, for FU202's code fix.</summary>
  public const string JsonFixtureHoldsProperty = "JsonFixtureHolds";

  private const string JsonFixtureFullName = "Flowthru.Data.Catalog.JsonFixtureAttribute";

  /// <summary>Diagnostic property: the item's catalog property name, for FU201's code fix.</summary>
  public const string ItemNameProperty = "ItemName";

  private const string Category = "Flowthru.FUnit";

  /// <summary>FU200: a test names a check or observation label the item doesn't have.</summary>
  public static readonly DiagnosticDescriptor Fu200 =
    new(
      id: "FU200",
      title: "Unknown check or observation label",
      messageFormat: "Item '{0}' has no {1} labelled \"{2}\"{3}",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "Item tests name checks by their exact label. A label no check on the item has "
        + "would fail the test at run time. Items whose checks are built in helper methods are "
        + "not analyzed; the test run reports their unknown labels instead."
    );

  /// <summary>FU201: an item has tests, but none of them fails one of its checks.</summary>
  public static readonly DiagnosticDescriptor Fu201 =
    new(
      id: "FU201",
      title: "Check no test fails",
      messageFormat: "No test of item '{0}' fails the check \"{1}\"",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Warning,
      isEnabledByDefault: true,
      description: "A check that no test fails could be wrong without anyone noticing: a condition "
        + "that is always true passes every fixture. Add a test whose fixture breaks the check and "
        + "that declares [Fails(label: ...)], or asserts report.Failed(...) on in-memory rows. Only "
        + "items with an [FUnitItemTests] class are reported."
    );

  /// <summary>FU202: a fixture's format can't hold the item under test.</summary>
  public static readonly DiagnosticDescriptor Fu202 =
    new(
      id: "FU202",
      title: "Fixture format can't hold the item",
      messageFormat: "{0} can't hold item '{1}': {2}",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "Each fixture format declares, with [FixtureHolds] on its attribute, whether it "
        + "holds rows or a single value and what the schema must be, and the message names the "
        + "rule this item breaks. Use a format that holds the item: a [JsonFixture] holds rows "
        + "or a single value of any [FlowthruSchema] record."
    );

  /// <summary>FU203: a method of an item-test class that never runs as a test.</summary>
  public static readonly DiagnosticDescriptor Fu203 =
    new(
      id: "FU203",
      title: "Item-test method is not a test",
      messageFormat: "'{0}' is not a test: add a fixture attribute ([JsonFixture], …) or [FUnitItemTest]",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Warning,
      isEnabledByDefault: true,
      description: "FUnit runs a method of an [FUnitItemTests] class only when it names a fixture or "
        + "is marked [FUnitItemTest]. A public void method, or one with outcome attributes, that has "
        + "neither is silently skipped. Make helpers private to keep them out of this check."
    );

  /// <summary>FU204: an <c>[FUnitItemTest]</c> method also names fixtures.</summary>
  public static readonly DiagnosticDescriptor Fu204 =
    new(
      id: "FU204",
      title: "Inline item test ignores its fixtures",
      messageFormat: "'{0}' is marked [FUnitItemTest], so its fixture attributes are ignored; "
        + "remove [FUnitItemTest] to run it against the fixtures",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Warning,
      isEnabledByDefault: true
    );

  /// <summary>FU205: an <c>[FUnitItemTest]</c> method has outcome attributes.</summary>
  public static readonly DiagnosticDescriptor Fu205 =
    new(
      id: "FU205",
      title: "Inline item test ignores outcome attributes",
      messageFormat: "'{0}' is marked [FUnitItemTest], so [{1}] is ignored; assert on the report "
        + "Evaluate returns instead",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Warning,
      isEnabledByDefault: true,
      description: "An inline test builds its own rows and evaluates them in its body, so FUnit has "
        + "no report to hold [Fails], [Passes], [Skips] or [FailsToLoad] against."
    );

  /// <summary>FU206: a fixture test's signature isn't one FUnit can call.</summary>
  public static readonly DiagnosticDescriptor Fu206 =
    new(
      id: "FU206",
      title: "Fixture test signature FUnit can't call",
      messageFormat: "Fixture test '{0}' must take no parameters or one ItemReport<TRow>; FUnit has "
        + "nothing else to pass it",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "FUnit runs a fixture test once per fixture and passes it the fixture's report, "
        + "or nothing. Any other parameter would fail the test at run time."
    );

  /// <summary>FU207: a <c>[FailsToLoad]</c> test expects a declared check to fail or pass.</summary>
  public static readonly DiagnosticDescriptor Fu207 =
    new(
      id: "FU207",
      title: "Outcome can't hold on a fixture that doesn't load",
      messageFormat: "'{0}' declares [FailsToLoad], so \"{1}\" never runs and [{2}] can't hold",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "When a fixture doesn't load, the item's declared checks have no rows to judge "
        + "and are skipped, so [Fails] or [Passes] on one of them fails the test every time. "
        + "Only the built-in checks, which run before the load, can pass or fail."
    );

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(Fu200, Fu201, Fu202, Fu203, Fu204, Fu205, Fu206, Fu207);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSymbolAction(AnalyzeTestClass, SymbolKind.NamedType);
    context.RegisterSymbolAction(AnalyzeCatalog, SymbolKind.NamedType);
  }

  // FU201 looks across every test class of an item, so it runs on the
  // catalog the test classes are nested in.
  private static void AnalyzeCatalog(SymbolAnalysisContext context)
  {
    var catalog = (INamedTypeSymbol)context.Symbol;
    var testClasses = catalog
      .GetTypeMembers()
      .Select(t =>
        (Class: t, Subject: ItemUnderTest.Of(t, context.Compilation, context.CancellationToken))
      )
      .Where(t => t.Subject is not null)
      .GroupBy(t => t.Subject!.Property, SymbolEqualityComparer.Default);
    foreach (var item in testClasses)
    {
      var subject = item.First().Subject!;
      if (subject.Checks is not { } checks)
        continue;
      var failed = new HashSet<string>(
        item.SelectMany(t =>
          t.Class.GetMembers()
            .OfType<IMethodSymbol>()
            .Where(m => m.MethodKind == MethodKind.Ordinary)
            .SelectMany(m =>
              ItemTestMethod.Read(m, context.Compilation, context.CancellationToken).FailedLabels
            )
        )
      );
      var reported = new HashSet<string>();
      foreach (var check in checks.Where(c => !c.IsObservation))
      {
        if (failed.Contains(check.Label) || !reported.Add(check.Label))
          continue;
        context.ReportDiagnostic(
          Diagnostic.Create(
            Fu201,
            check.Location,
            ImmutableDictionary<string, string?>.Empty.Add(ItemNameProperty, subject.ItemName),
            subject.ItemName,
            check.Label
          )
        );
      }
    }
  }

  private static void AnalyzeTestClass(SymbolAnalysisContext context)
  {
    var testClass = (INamedTypeSymbol)context.Symbol;
    var subject = ItemUnderTest.Of(testClass, context.Compilation, context.CancellationToken);
    if (subject is null)
      return;

    var methods = testClass
      .GetMembers()
      .OfType<IMethodSymbol>()
      .Where(m => m.MethodKind == MethodKind.Ordinary)
      .Select(m => ItemTestMethod.Read(m, context.Compilation, context.CancellationToken))
      .ToList();
    // A reworded label is too far from its old text to look like a typo, but
    // it's then the one declared check that no test names.
    var named = new HashSet<string>(
      methods.SelectMany(m =>
        m.Outcomes.Select(o => o.Use.Label).Concat(m.BodyLabels.Select(u => u.Label))
      )
    );
    var unnamed = (subject.Checks ?? ImmutableArray<DeclaredCheck>.Empty)
      .Where(c => !c.IsObservation)
      .Select(c => c.Label)
      .Where(l => !named.Contains(l))
      .Distinct()
      .ToList();
    var reworded = unnamed.Count == 1 ? unnamed[0] : null;
    var json = context.Compilation.GetTypeByMetadataName(JsonFixtureFullName);

    foreach (var method in methods)
    {
      ReportShape(context, method);
      ReportUnreachableOutcomes(context, subject, method);
      foreach (var fixture in method.Fixtures)
      {
        if (FixtureRule.Violation(fixture.AttributeClass!, subject.ItemType) is not { } reason)
          continue;
        var properties = ImmutableDictionary<string, string?>.Empty;
        if (
          json is not null
          && !SymbolEqualityComparer.Default.Equals(json, fixture.AttributeClass)
          && FixtureRule.Violation(json, subject.ItemType) is null
        )
          properties = properties.Add(JsonFixtureHoldsProperty, "true");
        context.ReportDiagnostic(
          Diagnostic.Create(
            Fu202,
            fixture.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
              ?? Location.None,
            properties,
            ShortName(fixture.AttributeClass!),
            subject.ItemName,
            reason
          )
        );
      }
      foreach (var (_, use) in method.Outcomes)
        ReportIfUnknown(context.ReportDiagnostic, subject, use, includeBuiltins: true, reworded);
      foreach (var use in method.BodyLabels)
        ReportIfUnknown(
          context.ReportDiagnostic,
          subject,
          use,
          includeBuiltins: !method.IsInlineOnly,
          reworded
        );
    }
  }

  private static void ReportShape(SymbolAnalysisContext context, ItemTestMethod method)
  {
    var symbol = method.Symbol;
    var name = symbol.Locations.FirstOrDefault() ?? Location.None;
    if (method.Inline is null && method.Fixtures.IsEmpty)
    {
      var looksLikeATest =
        symbol.DeclaredAccessibility == Accessibility.Public
        && symbol.ReturnsVoid
        && !symbol.IsStatic
        && !symbol.IsOverride;
      if (looksLikeATest || !method.Outcomes.IsEmpty || method.FailsToLoad is not null)
        context.ReportDiagnostic(Diagnostic.Create(Fu203, name, symbol.Name));
      return;
    }
    if (method.Inline is not null && !method.Fixtures.IsEmpty)
    {
      context.ReportDiagnostic(Diagnostic.Create(Fu204, name, symbol.Name));
      return;
    }
    if (method.Inline is null)
    {
      if (!HasCallableSignature(symbol))
        context.ReportDiagnostic(Diagnostic.Create(Fu206, name, symbol.Name));
      return;
    }
    var ignored = method.Outcomes.Select(o => o.Attribute);
    if (method.FailsToLoad is { } failsToLoad)
      ignored = new[] { failsToLoad }.Concat(ignored);
    foreach (var attribute in ignored)
    {
      var location =
        attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
        ?? name;
      context.ReportDiagnostic(
        Diagnostic.Create(Fu205, location, symbol.Name, ShortName(attribute.AttributeClass!))
      );
    }
  }

  /// <summary>
  /// FU207: on a fixture test marked <c>[FailsToLoad]</c>, each <c>[Fails]</c>
  /// or <c>[Passes]</c> naming a check that isn't built in.
  /// </summary>
  private static void ReportUnreachableOutcomes(
    SymbolAnalysisContext context,
    ItemUnderTest subject,
    ItemTestMethod method
  )
  {
    if (method.FailsToLoad is null || method.Inline is not null || method.Fixtures.IsEmpty)
      return;
    foreach (var (attribute, use) in method.Outcomes)
    {
      var kind = attribute.AttributeClass?.ToDisplayString();
      if (
        kind
          is not (ItemTestMethod.FailsAttributeFullName or ItemTestMethod.PassesAttributeFullName)
        || subject.Builtins.Contains(use.Label)
      )
        continue;
      context.ReportDiagnostic(
        Diagnostic.Create(
          Fu207,
          attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
            ?? use.Location,
          method.Symbol.Name,
          use.Label,
          ShortName(attribute.AttributeClass!)
        )
      );
    }
  }

  /// <summary>
  /// Whether FUnit can call fixture test <paramref name="method"/>: no
  /// parameters, or one by-value parameter that takes an <c>ItemReport</c>
  /// (<c>ItemReport</c>, <c>ItemReport&lt;TRow&gt;</c>, or a base of it).
  /// Mirrors <c>FUnitCatalogContext.RunItemTest</c>.
  /// </summary>
  internal static bool HasCallableSignature(IMethodSymbol method)
  {
    if (method.Parameters.Length == 0)
      return true;
    if (method.Parameters.Length != 1 || method.Parameters[0].RefKind != RefKind.None)
      return false;
    return IsReportParameter(method.Parameters[0].Type);
  }

  /// <summary>Whether a parameter of type <paramref name="type"/> can receive the fixture's report.</summary>
  public static bool IsReportParameter(ITypeSymbol type)
  {
    if (type.SpecialType == SpecialType.System_Object)
      return true;
    var name = type.OriginalDefinition.ToDisplayString();
    return name == ItemTestMethod.ItemReportFullName
      || name.StartsWith(ItemTestMethod.ItemReportFullName + "<");
  }

  /// <summary>An attribute class's name as written in brackets: <c>CsvFixture</c>.</summary>
  private static string ShortName(INamedTypeSymbol attribute) =>
    attribute.Name.EndsWith("Attribute")
      ? attribute.Name.Substring(0, attribute.Name.Length - "Attribute".Length)
      : attribute.Name;

  private static void ReportIfUnknown(
    System.Action<Diagnostic> report,
    ItemUnderTest subject,
    LabelUse use,
    bool includeBuiltins,
    string? reworded
  )
  {
    var label = use.Label;
    if (subject.Checks is not { } checks)
      return;
    // report.Observed(label:) names an observation; everything else a check.
    var observed = use.Member == "Observed";
    var known = checks.Where(c => c.IsObservation == observed).Select(c => c.Label);
    if (includeBuiltins && !observed)
      known = known.Concat(subject.Builtins);
    var candidates = known.Distinct().ToList();
    if (candidates.Contains(label))
      return;

    var suggestion = LabelSuggestion.Closest(label, candidates) ?? reworded;
    var properties = ImmutableDictionary<string, string?>.Empty;
    if (suggestion is not null)
      properties = properties.Add(SuggestionProperty, suggestion);
    report(
      Diagnostic.Create(
        Fu200,
        use.Location,
        properties,
        subject.ItemName,
        observed ? "observation" : "check",
        label,
        suggestion is null ? "." : $"; did you mean \"{suggestion}\"?"
      )
    );
  }
}

/// <summary>
/// The item an <c>[FUnitItemTests]</c> class tests: its name, type, and the
/// checks it declares (<c>null</c> when they can't be attributed).
/// </summary>
internal sealed class ItemUnderTest
{
  private ItemUnderTest(
    string itemName,
    IPropertySymbol property,
    ImmutableArray<DeclaredCheck>? checks,
    ImmutableArray<string> builtins
  )
  {
    ItemName = itemName;
    Property = property;
    Checks = checks;
    Builtins = builtins;
  }

  /// <summary>The catalog property that declares the item, as named in <c>[FUnitItemTests]</c>.</summary>
  public string ItemName { get; }

  /// <summary>The catalog property that declares the item.</summary>
  public IPropertySymbol Property { get; }

  /// <summary>The item's type: <c>T</c> of the property's <c>IItem&lt;T&gt;</c>, or <c>null</c>.</summary>
  public ITypeSymbol? ItemType =>
    (
      Property.Type is INamedTypeSymbol { Name: "IItem", Arity: 1 } direct
        ? direct
        : Property.Type.AllInterfaces.FirstOrDefault(i => i.Name == "IItem" && i.Arity == 1)
    )?.TypeArguments[0];

  /// <summary>The checks the item declares, or <c>null</c> when they can't be attributed.</summary>
  public ImmutableArray<DeclaredCheck>? Checks { get; }

  /// <summary>The built-in check labels (<c>BuiltinChecks</c> constants).</summary>
  public ImmutableArray<string> Builtins { get; }

  /// <summary>The item <paramref name="testClass"/> tests, or <c>null</c> if it isn't an item-test class.</summary>
  public static ItemUnderTest? Of(
    INamedTypeSymbol testClass,
    Compilation compilation,
    System.Threading.CancellationToken ct
  )
  {
    var marker = testClass
      .GetAttributes()
      .FirstOrDefault(a =>
        a.AttributeClass?.ToDisplayString() == ItemTestAnalyzer.ItemTestsAttributeFullName
      );
    if (marker is null || marker.ConstructorArguments.Length == 0)
      return null;
    if (marker.ConstructorArguments[0].Value is not string itemName)
      return null;
    var property = FindProperty(testClass.ContainingType, itemName);
    if (property is null)
      return null;
    return new ItemUnderTest(
      itemName,
      property,
      ItemCheckAttribution.Read(property, compilation, ct),
      BuiltinLabels(compilation)
    );
  }

  private static IPropertySymbol? FindProperty(INamedTypeSymbol? catalog, string name)
  {
    for (var t = catalog; t is not null; t = t.BaseType)
    {
      if (t.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault() is { } property)
        return property;
    }
    return null;
  }

  private static ImmutableArray<string> BuiltinLabels(Compilation compilation) =>
    compilation.GetTypeByMetadataName(ItemTestAnalyzer.BuiltinChecksFullName) is { } builtins
      ? builtins
        .GetMembers()
        .OfType<IFieldSymbol>()
        .Where(f => f.IsConst && f.ConstantValue is string)
        .Select(f => (string)f.ConstantValue!)
        .ToImmutableArray()
      : ImmutableArray<string>.Empty;
}
