using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Storage;

/// <summary>
/// FT1418: an object initializer or <c>with</c> expression on
/// <c>Flowthru.Data.Storage.StorageTraits</c> assigns a member that is removed.
/// The assignment no longer binds, so this reports it next to the compiler's
/// error with what replaces it, and the code fix deletes it.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StorageTraitRemovedAnalyzer : DiagnosticAnalyzer
{
  /// <summary>The full name of the record whose members are removed.</summary>
  public const string StorageTraitsName = "Flowthru.Data.Storage.StorageTraits";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(StorageDiagnostics.StorageTraitRemoved);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.SimpleAssignmentExpression);
  }

  private static void Analyze(SyntaxNodeAnalysisContext context)
  {
    var assignment = (AssignmentExpressionSyntax)context.Node;
    if (
      assignment.Left is not IdentifierNameSyntax { Identifier.ValueText: var name }
      || !StorageDiagnostics.RemovedStorageTraits.TryGetValue(name, out var replacement)
      || assignment.Parent
        is not InitializerExpressionSyntax
        {
          Parent: BaseObjectCreationExpressionSyntax or WithExpressionSyntax
        } initializer
      || context.SemanticModel.GetSymbolInfo(assignment.Left, context.CancellationToken).Symbol
        is not null
      || context
        .SemanticModel.GetTypeInfo(initializer.Parent!, context.CancellationToken)
        .Type?.ToDisplayString() != StorageTraitsName
    )
      return;

    context.ReportDiagnostic(
      Diagnostic.Create(
        StorageDiagnostics.StorageTraitRemoved,
        assignment.GetLocation(),
        name,
        replacement
      )
    );
  }
}
