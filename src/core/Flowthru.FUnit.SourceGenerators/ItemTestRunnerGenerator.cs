using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Flowthru.FUnit.SourceGenerators;

/// <summary>
/// Emits test-framework runners for FUnit item tests (ADR 0015): classes
/// marked <c>[FUnitItemTests(nameof(Item))]</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item>A method with fixture attributes (subclasses of
///     <c>Flowthru.Data.Catalog.FixtureAttribute</c>) becomes one test per
///     fixture, each calling <c>RunItemTest(method, index, fixturePath)</c>. One
///     fixture keeps the method's name; stacked fixtures append the
///     fixture's file name: <c>OutOfRange__rating_over_one</c>.</item>
///   <item>A method marked <c>[FUnitItemTest]</c> is forwarded as is, like a
///     step test.</item>
/// </list>
/// </remarks>
[Generator]
public sealed class ItemTestRunnerGenerator : IIncrementalGenerator
{
  private const string ItemTestsAttribute = "Flowthru.Step.Testing.FUnitItemTestsAttribute";
  private const string InlineItemTestAttribute = "Flowthru.Step.Testing.FUnitItemTestAttribute";
  private const string FixtureAttribute = "Flowthru.Data.Catalog.FixtureAttribute";

  private sealed record TestClass(
    string Namespace,
    string BaseClassRef,
    bool IsAbstract,
    ImmutableArray<string> Methods
  );

  /// <inheritdoc/>
  public void Initialize(IncrementalGeneratorInitializationContext context)
  {
    var classes = context
      .SyntaxProvider.ForAttributeWithMetadataName(
        ItemTestsAttribute,
        predicate: static (_, _) => true,
        // An abstract test class can't run; a concrete subclass that runs its
        // tests is the author's to write.
        transform: static (ctx, _) => Collect((INamedTypeSymbol)ctx.TargetSymbol)
      )
      .Where(static c => c is not null)
      .Collect();

    var framework = context.CompilationProvider.Select(
      static (compilation, _) => TestFrameworks.Detect(compilation)
    );

    context.RegisterSourceOutput(
      framework.Combine(classes),
      static (ctx, pair) =>
      {
        if (pair.Left == TestFramework.None)
          return;
        foreach (var testClass in pair.Right)
        {
          if (testClass!.IsAbstract || testClass.Methods.Length == 0)
            continue;
          TestFrameworks.EmitRunner(
            ctx,
            pair.Left,
            testClass.Namespace,
            testClass.BaseClassRef,
            testClass.Methods
          );
        }
      }
    );
  }

  private static TestClass Collect(INamedTypeSymbol type)
  {
    var ns = type.ContainingNamespace is { IsGlobalNamespace: false }
      ? type.ContainingNamespace.ToDisplayString()
      : "";
    var fqn = type.ToDisplayString();
    var baseRef = ns.Length > 0 && fqn.StartsWith(ns + ".") ? fqn.Substring(ns.Length + 1) : fqn;

    var methods = ImmutableArray.CreateBuilder<string>();
    foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
    {
      if (method.MethodKind != MethodKind.Ordinary)
        continue;
      var attributes = method.GetAttributes();
      if (attributes.Any(a => a.AttributeClass?.ToDisplayString() == InlineItemTestAttribute))
      {
        methods.Add($"public new void {method.Name}() => base.{method.Name}();");
        continue;
      }
      // Each fixture with its index among the method's fixture attributes (in
      // declaration order, as reflection reads them), so stacked fixtures
      // naming one file run as themselves.
      var fixtures = attributes
        .Where(a => DerivesFrom(a.AttributeClass, FixtureAttribute))
        .Select(
          (a, index) =>
            (
              Index: index,
              Path: a.ConstructorArguments.Length > 0
                ? a.ConstructorArguments[0].Value as string
                : null
            )
        )
        .Where(f => f.Path is not null)
        .ToList();
      // A runner method with the user method's name hides it only when the
      // user method also takes no parameters.
      var hides = method.Parameters.Length == 0 ? "new " : "";
      if (fixtures.Count == 1)
      {
        methods.Add(
          $"public {hides}void {method.Name}() => {RunCall(method.Name, fixtures[0].Index, fixtures[0].Path!)}"
        );
        continue;
      }
      var used = new HashSet<string>();
      foreach (var (index, path) in fixtures)
      {
        var name = $"{method.Name}__{Identifier(path!)}";
        for (var i = 2; !used.Add(name); i++)
          name = $"{method.Name}__{Identifier(path!)}_{i}";
        methods.Add($"public void {name}() => {RunCall(method.Name, index, path!)}");
      }
    }
    return new TestClass(ns, baseRef, type.IsAbstract, methods.ToImmutable());
  }

  private static bool DerivesFrom(INamedTypeSymbol? type, string baseName)
  {
    for (var t = type?.BaseType; t is not null; t = t.BaseType)
    {
      if (t.ToDisplayString() == baseName)
        return true;
    }
    return false;
  }

  /// <summary>The fixture's file name without extension, as an identifier part.</summary>
  private static string Identifier(string path)
  {
    var file = path.Replace('\\', '/');
    file = file.Substring(file.LastIndexOf('/') + 1);
    var dot = file.LastIndexOf('.');
    if (dot > 0)
      file = file.Substring(0, dot);
    var sb = new StringBuilder();
    foreach (var c in file)
      sb.Append(char.IsLetterOrDigit(c) ? c : '_');
    return sb.Length == 0 ? "fixture" : sb.ToString();
  }

  private static string RunCall(string method, int index, string path) =>
    $"RunItemTest(\"{method}\", {index}, {Literal(path)});";

  private static string Literal(string value) =>
    Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true);
}
