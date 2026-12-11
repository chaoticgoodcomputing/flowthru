using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Flowthru.Core.SourceGenerators.Step;

/// <summary>
/// FT1425: a <c>FlowBuilder.AddStep</c> call passes, as one of its
/// <c>outputs:</c>, a catalog item whose binding can only be read in at least
/// one environment (<see cref="BindingWritabilitySymbols"/>).
/// </summary>
/// <remarks>
/// <para>
/// The binding's type is only known from a semantic model of the catalog's
/// own file, and the step is usually in another. So the analyzer judges each
/// Flowthru <c>.Bind(…)</c> in the file it is written in, notes each step
/// output, and matches them once the compilation has been read: the
/// diagnostic is a compilation-end one, reported on build (and by an IDE
/// that analyzes the whole solution).
/// </para>
/// <para>
/// The declaration is read as every declaration reader reads it, helpers
/// included (<see cref="ItemDeclarationSyntax"/>). A catalog in another
/// project is judged from the <c>DeclaredCapabilitiesAttribute</c> its
/// generator wrote (<c>Unwritable</c>). A declaration it can't read, a
/// directory of a read-only format, and an arm typed only as
/// <c>IBinding&lt;T&gt;</c> are left to hermetic pre-flight (FT3013).
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnwritableItemOutputAnalyzer : DiagnosticAnalyzer
{
  private const string OutputsParameterName = "outputs";

  private const string AttributeMetadataName =
    "Flowthru.Data.Catalog.DeclaredCapabilitiesAttribute";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.UnwritableItemInOutputPosition);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      if (
        start.Compilation.GetTypeByMetadataName(
          BindingWritabilitySymbols.WritableFormatMetadataName
        )
        is null
      )
        return;
      var unwritable = new ConcurrentDictionary<(SyntaxTree, TextSpan), string>();
      var outputs =
        new ConcurrentQueue<(IPropertySymbol Property, Location Location, string Name)>();

      start.RegisterSyntaxNodeAction(
        ctx =>
        {
          var invocation = (InvocationExpressionSyntax)ctx.Node;
          if (
            invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Bind" }
          )
          {
            if (
              BindingWritabilitySymbols.Reason(
                ctx.SemanticModel,
                invocation,
                ctx.CancellationToken
              ) is
              { } reason
            )
              unwritable[(invocation.SyntaxTree, invocation.Span)] = reason;
            return;
          }
          if (
            StepItemArguments.AddStep(ctx.SemanticModel, invocation, ctx.CancellationToken)
              is not { } method
            || StepItemArguments.Argument(invocation, method, OutputsParameterName)
              is not { } argument
          )
            return;
          foreach (var leaf in StepItemArguments.Leaves(argument.Expression))
          {
            if (
              StepItemArguments.Property(ctx.SemanticModel, leaf, ctx.CancellationToken) is
              { } property
            )
              outputs.Enqueue((property, leaf.GetLocation(), property.Name));
          }
        },
        SyntaxKind.InvocationExpression
      );

      start.RegisterCompilationEndAction(end =>
      {
        var attribute = end.Compilation.GetTypeByMetadataName(AttributeMetadataName);
        var exported = new ConcurrentDictionary<
          IAssemblySymbol,
          ImmutableDictionary<(string, string), string>
        >(SymbolEqualityComparer.Default);
        foreach (var (property, location, name) in outputs)
        {
          if (
            Reason(
              property,
              end.Compilation,
              unwritable,
              attribute,
              exported,
              end.CancellationToken
            ) is
            { } reason
          )
            end.ReportDiagnostic(
              Diagnostic.Create(
                CatalogDiagnostics.UnwritableItemInOutputPosition,
                location,
                name,
                reason
              )
            );
        }
      });
    });
  }

  private static string? Reason(
    IPropertySymbol property,
    Compilation compilation,
    ConcurrentDictionary<(SyntaxTree, TextSpan), string> unwritable,
    INamedTypeSymbol? attribute,
    ConcurrentDictionary<IAssemblySymbol, ImmutableDictionary<(string, string), string>> exported,
    System.Threading.CancellationToken cancellationToken
  )
  {
    if (!property.DeclaringSyntaxReferences.IsEmpty)
    {
      foreach (
        var syntax in property
          .DeclaringSyntaxReferences.Select(r => r.GetSyntax(cancellationToken))
          .OfType<PropertyDeclarationSyntax>()
      )
      {
        var declaration = ItemDeclarationSyntax.Of(
          syntax,
          property,
          compilation,
          cancellationToken
        );
        if (declaration is null)
          continue;
        foreach (var bind in declaration.Binds)
        {
          if (unwritable.TryGetValue((bind.SyntaxTree, bind.Span), out var reason))
            return reason;
        }
      }
      return null;
    }
    if (attribute is null)
      return null;
    var byItem = exported.GetOrAdd(property.ContainingAssembly, a => Exported(a, attribute));
    return byItem.TryGetValue(
      (property.ContainingType.ToDisplayString(), property.Name),
      out var exportedReason
    )
      ? exportedReason
      : null;
  }

  private static ImmutableDictionary<(string, string), string> Exported(
    IAssemblySymbol assembly,
    INamedTypeSymbol attribute
  )
  {
    var found = ImmutableDictionary.CreateBuilder<(string, string), string>();
    foreach (
      var data in assembly
        .GetAttributes()
        .Where(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attribute))
    )
    {
      if (
        data.ConstructorArguments.Length < 2
        || data.ConstructorArguments[0].Value is not ITypeSymbol catalog
        || data.ConstructorArguments[1].Value is not string property
      )
        continue;
      var reason = data
        .NamedArguments.Where(n => n.Key == "Unwritable")
        .Select(n => n.Value.Value as string)
        .FirstOrDefault(r => r is not null);
      if (reason is not null)
        found[(catalog.ToDisplayString(), property)] = reason;
    }
    return found.ToImmutable();
  }
}
