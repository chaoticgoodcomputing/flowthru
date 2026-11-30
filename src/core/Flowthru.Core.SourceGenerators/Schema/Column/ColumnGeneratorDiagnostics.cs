using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Schema.Column;

/// <summary>
/// Diagnostic descriptors for the <c>[FlowthruColumn]</c> source generator.
/// </summary>
public static class ColumnGeneratorDiagnostics
{
  private const string Category = "Flowthru.Schema";

  /// <summary>
  /// FT1003: The backing type provided to <c>[FlowthruColumn]</c> is not a
  /// recognized scalar type.
  /// </summary>
  public static readonly DiagnosticDescriptor InvalidBackingType =
    new(
      id: "FT1003",
      title: "FlowthruColumn backing type must be a recognized scalar",
      messageFormat: "The backing type '{0}' is not a recognized scalar. Use a CLR primitive, enum, byte[], BCL scalar struct, or IScalar implementor.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
    );

  /// <summary>
  /// FT1004: The same NewType name is declared with conflicting backing types.
  /// All uses of <c>[FlowthruColumn]</c> with the same property type must
  /// agree on a single backing type.
  /// </summary>
  public static readonly DiagnosticDescriptor InconsistentBackingType =
    new(
      id: "FT1004",
      title: "FlowthruColumn declarations disagree on backing type",
      messageFormat: "The NewType '{0}' is declared with conflicting backing types: {1}. All uses of [FlowthruColumn] referencing the same NewType name must agree on the backing type.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
    );

  /// <summary>
  /// FT1006: The same NewType is given two different <c>Definition</c>s. A
  /// NewType carries one authoritative definition (ADR 0016), written once.
  /// </summary>
  public static readonly DiagnosticDescriptor ConflictingDefinition =
    new(
      id: "FT1006",
      title: "FlowthruColumn declarations disagree on Definition",
      messageFormat: "The NewType '{0}' is given conflicting Definitions: {1}. A NewType has one definition; write it on one [FlowthruColumn] and remove it from the others.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      customTags: WellKnownDiagnosticTags.CompilationEnd
    );
}
