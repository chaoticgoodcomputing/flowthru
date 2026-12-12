using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Step;

/// <summary>
/// Analyzer that emits <c>FT1102</c> when a <c>FlowBuilder.AddStep</c>
/// invocation supplies an <c>outputs:</c> argument whose static type
/// implements <c>IReadOnlyItem&lt;T&gt;</c>, names a catalog item bound
/// to configuration (<c>.Bind(b =&gt; b.FromConfiguration().AtSection(…))</c>),
/// or names a catalog item whose declaration is <c>.ReadOnly()</c>: such items
/// must be inputs only.
/// </summary>
/// <remarks>
/// <para>
/// The analyzer walks tuple literals so multi-output steps that pass
/// outputs as <c>(o1, badConfig)</c> still surface the violation. It
/// uses a cheap syntactic gate on the method name <c>AddStep</c>
/// before consulting the semantic model, matching the pattern used
/// by <see cref="FlowthruStepAttributeAnalyzer"/>.
/// </para>
/// <para>
/// A <c>.ReadOnly()</c> declaration is read from source in this compilation,
/// or from the <c>DeclaredCapabilitiesAttribute</c> Flowthru generates on a
/// catalog in another project. A declaration it can't read (an anchor built by
/// a helper) is left to hermetic pre-flight (FT3010).
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ReadOnlyItemOutputAnalyzer : DiagnosticAnalyzer
{
  internal const string ReadOnlyItemInterfaceFullName = "Flowthru.Data.Catalog.IReadOnlyItem<T>";
  internal const string OutputsParameterName = "outputs";
  internal const string ConfigurationBindingMethodName = "FromConfiguration";
  internal const string ConfigurationBindingBuilderFullName =
    "Flowthru.Data.Catalog.ConfigurationBindingBuilder<T>";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(StepDiagnostics.ReadOnlyItemInOutputPosition);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var exported = new ConcurrentDictionary<
        IAssemblySymbol,
        ImmutableDictionary<(string Catalog, string Property), ImmutableArray<string>>
      >(SymbolEqualityComparer.Default);
      start.RegisterSyntaxNodeAction(
        ctx => AnalyzeInvocation(ctx, exported),
        SyntaxKind.InvocationExpression
      );
    });
  }

  private static void AnalyzeInvocation(
    SyntaxNodeAnalysisContext context,
    ConcurrentDictionary<
      IAssemblySymbol,
      ImmutableDictionary<(string Catalog, string Property), ImmutableArray<string>>
    > exported
  )
  {
    var invocation = (InvocationExpressionSyntax)context.Node;
    if (
      StepItemArguments.AddStep(context.SemanticModel, invocation, context.CancellationToken)
        is not { } methodSymbol
      || StepItemArguments.Argument(invocation, methodSymbol, OutputsParameterName)
        is not { } outputsArg
    )
    {
      // Not FlowBuilder.AddStep, or an overload (a sink step) with no outputs.
      return;
    }

    foreach (var expression in StepItemArguments.Leaves(outputsArg.Expression))
    {
      var typeInfo = context.SemanticModel.GetTypeInfo(expression, context.CancellationToken);
      var resolvedType = typeInfo.Type ?? typeInfo.ConvertedType;
      if (resolvedType is null)
      {
        continue;
      }

      if (
        ImplementsReadOnlyItem(resolvedType)
        || IsConfigurationBoundMember(context.SemanticModel, expression, context.CancellationToken)
        || StepItemArguments.Declares(
          context.SemanticModel,
          expression,
          ItemDeclarationSyntax.ReadOnly,
          exported,
          context.CancellationToken
        )
      )
      {
        context.ReportDiagnostic(
          Diagnostic.Create(
            StepDiagnostics.ReadOnlyItemInOutputPosition,
            expression.GetLocation(),
            DisplayName(expression, resolvedType)
          )
        );
      }
    }
  }

  // ── Helpers ─────────────────────────────────────────────────────────────

  /// <summary>
  /// True when <paramref name="type"/> implements
  /// <c>Flowthru.Data.Catalog.IReadOnlyItem&lt;T&gt;</c> for any
  /// <c>T</c>. Walks the full interface set (constructed-generic
  /// equality on the unbound definition).
  /// </summary>
  private static bool ImplementsReadOnlyItem(ITypeSymbol type)
  {
    foreach (var iface in type.AllInterfaces)
    {
      if (!iface.IsGenericType)
        continue;
      var unbound = iface.OriginalDefinition.ToDisplayString();
      // The default ToDisplayString uses the unbound form
      // "Flowthru.Data.Catalog.IReadOnlyItem<T>", matching our constant.
      if (unbound == ReadOnlyItemInterfaceFullName)
      {
        return true;
      }
    }

    // Also check the type itself if it is the interface directly
    // (analyzer test scenarios pass an IReadOnlyItem<T>-typed parameter).
    if (
      type is INamedTypeSymbol named
      && named.IsGenericType
      && named.OriginalDefinition.ToDisplayString() == ReadOnlyItemInterfaceFullName
    )
    {
      return true;
    }

    return false;
  }

  /// <summary>
  /// True when <paramref name="expression"/> names a property or field whose
  /// declaration, in this compilation, binds the item to configuration
  /// (<c>b.FromConfiguration().AtSection(…)</c>). Such an item is typed
  /// <c>IItem&lt;T&gt;</c> because <c>Declare</c> returns that, so its type
  /// can't mark it read-only.
  /// </summary>
  /// <remarks>
  /// A catalog compiled in another assembly carries no declaration syntax,
  /// so its configuration-bound items are not caught here; the item's
  /// <c>Save</c> still fails at run time.
  /// </remarks>
  private static bool IsConfigurationBoundMember(
    SemanticModel model,
    ExpressionSyntax expression,
    System.Threading.CancellationToken cancellationToken
  )
  {
    var symbol = model.GetSymbolInfo(expression, cancellationToken).Symbol;
    if (symbol is not (IPropertySymbol or IFieldSymbol))
    {
      return false;
    }
    foreach (var reference in symbol.DeclaringSyntaxReferences)
    {
      var declaration = reference.GetSyntax(cancellationToken);
      // The context's model covers only the file being analyzed; a
      // declaration in another file is read from syntax.
      var sameTree = declaration.SyntaxTree == model.SyntaxTree;
      if (
        declaration
          .DescendantNodes()
          .OfType<InvocationExpressionSyntax>()
          .Any(i =>
            sameTree
              ? IsConfigurationBinding(model, i, cancellationToken)
              : IsConfigurationBindingSyntax(i)
          )
      )
      {
        return true;
      }
    }
    return false;
  }

  /// <summary>
  /// True when <paramref name="invocation"/> reads as Flowthru's
  /// <c>FromConfiguration()</c> from syntax alone: called on the parameter of
  /// the lambda a <c>.Bind(…)</c> call takes (<c>b =&gt; b.FromConfiguration()</c>).
  /// </summary>
  private static bool IsConfigurationBindingSyntax(InvocationExpressionSyntax invocation) =>
    invocation.Expression
      is MemberAccessExpressionSyntax
      {
        Name.Identifier.Text: ConfigurationBindingMethodName,
        Expression: IdentifierNameSyntax receiver,
      }
    && invocation.FirstAncestorOrSelf<LambdaExpressionSyntax>() is { } lambda
    && LambdaParameter(lambda) == receiver.Identifier.Text
    && lambda.Parent
      is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax bind } }
    && bind.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Bind" };

  private static string? LambdaParameter(LambdaExpressionSyntax lambda) =>
    lambda switch
    {
      SimpleLambdaExpressionSyntax simple => simple.Parameter.Identifier.Text,
      ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized =>
        parenthesized.ParameterList.Parameters[0].Identifier.Text,
      _ => null,
    };

  /// <summary>
  /// True when <paramref name="invocation"/> is Flowthru's
  /// <c>FromConfiguration()</c>: a method of that name that returns
  /// <c>Flowthru.Data.Catalog.ConfigurationBindingBuilder&lt;T&gt;</c>, not
  /// one that only shares the name.
  /// </summary>
  private static bool IsConfigurationBinding(
    SemanticModel model,
    InvocationExpressionSyntax invocation,
    System.Threading.CancellationToken cancellationToken
  ) =>
    invocation.Expression
      is MemberAccessExpressionSyntax { Name.Identifier.Text: ConfigurationBindingMethodName }
    && model.GetSymbolInfo(invocation, cancellationToken).Symbol
      is IMethodSymbol { ReturnType: INamedTypeSymbol returned }
    && returned.OriginalDefinition.ToDisplayString() == ConfigurationBindingBuilderFullName;

  private static string DisplayName(ExpressionSyntax expression, ITypeSymbol resolvedType) =>
    expression switch
    {
      IdentifierNameSyntax id => id.Identifier.Text,
      MemberAccessExpressionSyntax ma => ma.Name.Identifier.Text,
      _ => resolvedType.Name,
    };
}
