using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Local bindings name their root. Reports:
/// <list type="bullet">
///   <item>FT1421: <c>.AtPath("…")</c> on a file format or a directory binding,
///     given a relative path the compiler can read (a literal, a constant,
///     or an interpolated string whose leading text is relative). Any other
///     relative path fails pre-flight instead.</item>
///   <item>FT1422: the removed data root: a <c>UseDataRoot(…)</c> call on a
///     Flowthru builder, or a <c>dataRoot:</c> argument to
///     <c>new BindingContext(…)</c>. Neither binds any more, so this reports
///     them next to the compiler's error with what replaces them.</item>
/// </list>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LocalRootAnalyzer : DiagnosticAnalyzer
{
  /// <summary>
  /// The diagnostic property saying which FT1422 shape was found:
  /// <see cref="UseDataRootShape"/> or <see cref="DataRootArgumentShape"/>.
  /// </summary>
  public const string ShapeProperty = "Shape";

  /// <summary>A <c>UseDataRoot(directory)</c> call.</summary>
  public const string UseDataRootShape = "UseDataRoot";

  /// <summary>A <c>dataRoot: directory</c> argument to <c>new BindingContext(…)</c>.</summary>
  public const string DataRootArgumentShape = "dataRoot";

  private const string BuilderInterface = "Flowthru.Hosting.IFlowthruBuilder";
  private const string BindingContextType = "Flowthru.Data.Catalog.BindingContext";
  private const string FileFormatType = "Flowthru.Data.Catalog.FileFormat<T, TSelf>";
  private const string DirectoryBindingType = "Flowthru.Data.Catalog.DirectoryBinding<T>";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.RelativeAtPath, CatalogDiagnostics.DataRootRemoved);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    context.RegisterSyntaxNodeAction(AnalyzeCreation, SyntaxKind.ObjectCreationExpression);
  }

  private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
  {
    var invocation = (InvocationExpressionSyntax)context.Node;
    if (invocation.Expression is not MemberAccessExpressionSyntax access)
      return;
    switch (access.Name.Identifier.Text)
    {
      case "AtPath":
        AnalyzeAtPath(context, invocation, access);
        break;
      case "UseDataRoot":
        AnalyzeUseDataRoot(context, invocation, access);
        break;
    }
  }

  private static void AnalyzeAtPath(
    SyntaxNodeAnalysisContext context,
    InvocationExpressionSyntax invocation,
    MemberAccessExpressionSyntax access
  )
  {
    if (invocation.ArgumentList.Arguments.Count != 1)
      return;
    if (
      context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol
      is not IMethodSymbol method
    )
      return;
    var owner = method.ContainingType?.OriginalDefinition.ToDisplayString();
    if (owner is not (FileFormatType or DirectoryBindingType))
      return;
    var argument = invocation.ArgumentList.Arguments[0].Expression;
    if (ReadablePrefix(context, argument) is not { } path)
      return;
    if (path.Trim().Length == 0 || LocalPathSyntax.IsAbsoluteOrUri(path))
      return;
    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.RelativeAtPath,
        Location.Create(
          invocation.SyntaxTree,
          TextSpan.FromBounds(access.Name.SpanStart, invocation.Span.End)
        ),
        path
      )
    );
  }

  /// <summary>
  /// The path, or the start of it, that the compiler can read: a constant's
  /// value, or an interpolated string's leading text
  /// (<c>$"_03_Primary/{name}.parquet"</c> starts <c>_03_Primary/</c>).
  /// </summary>
  private static string? ReadablePrefix(
    SyntaxNodeAnalysisContext context,
    ExpressionSyntax argument
  )
  {
    if (
      context.SemanticModel.GetConstantValue(argument, context.CancellationToken) is
      { HasValue: true, Value: string path }
    )
      return path;
    return
      argument is InterpolatedStringExpressionSyntax { Contents: { Count: > 0 } contents }
      && contents[0] is InterpolatedStringTextSyntax text
      ? text.TextToken.ValueText
      : null;
  }

  private static void AnalyzeUseDataRoot(
    SyntaxNodeAnalysisContext context,
    InvocationExpressionSyntax invocation,
    MemberAccessExpressionSyntax access
  )
  {
    if (invocation.ArgumentList.Arguments.Count != 1)
      return;
    // A UseDataRoot that binds is someone else's method.
    if (
      context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not null
    )
      return;
    if (
      context.SemanticModel.GetTypeInfo(access.Expression, context.CancellationToken).Type
      is not ITypeSymbol receiver
    )
      return;
    if (!IsBuilder(receiver))
      return;
    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.DataRootRemoved,
        Location.Create(
          invocation.SyntaxTree,
          TextSpan.FromBounds(access.Name.SpanStart, invocation.Span.End)
        ),
        ImmutableDictionary<string, string?>.Empty.Add(ShapeProperty, UseDataRootShape),
        "UseDataRoot(…)",
        "BindRoot(LocalRoot.Data, …)"
      )
    );
  }

  private static void AnalyzeCreation(SyntaxNodeAnalysisContext context)
  {
    var creation = (ObjectCreationExpressionSyntax)context.Node;
    if (creation.ArgumentList is not { } arguments)
      return;
    var dataRoot = arguments.Arguments.FirstOrDefault(a =>
      a.NameColon?.Name.Identifier.Text == "dataRoot"
    );
    if (dataRoot is null)
      return;
    if (
      context.SemanticModel.GetTypeInfo(creation, context.CancellationToken).Type
      is not INamedTypeSymbol type
    )
      return;
    if (type.ToDisplayString() != BindingContextType)
      return;
    // A constructor that still takes dataRoot: is someone else's.
    if (context.SemanticModel.GetSymbolInfo(creation, context.CancellationToken).Symbol is not null)
      return;
    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.DataRootRemoved,
        dataRoot.GetLocation(),
        ImmutableDictionary<string, string?>.Empty.Add(ShapeProperty, DataRootArgumentShape),
        "BindingContext's dataRoot:",
        ".WithRoot(LocalRoot.Data, …) on the context"
      )
    );
  }

  private static bool IsBuilder(ITypeSymbol type) =>
    type.ToDisplayString() == BuilderInterface
    || type.AllInterfaces.Any(i => i.ToDisplayString() == BuilderInterface);
}
