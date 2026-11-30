using System.Diagnostics.CodeAnalysis;

namespace Flowthru.Data.Schema;

/// <summary>
/// The authoritative definition of a column NewType: a link to the business
/// definition of the concept it carries, such as an ontology IRI
/// ([ADR-0016](/src/core/docs/adr/0016-catalog-metadata.md)). Every schema
/// field typed with the NewType inherits the definition, which
/// <see cref="SchemaFields.Of"/> reports.
/// </summary>
/// <remarks>
/// The column NewType generator emits this attribute on a NewType whose
/// <c>[FlowthruColumn]</c> sets <see cref="FlowthruColumnAttribute.Definition"/>.
/// A hand-written <see cref="IScalar"/> NewType may carry it directly.
/// </remarks>
[ExcludeFromCodeCoverage]
[AttributeUsage(
  AttributeTargets.Struct | AttributeTargets.Class,
  Inherited = false,
  AllowMultiple = false
)]
public sealed class ColumnDefinitionAttribute : Attribute
{
  /// <summary>The definition's URI, such as <c>https://ontology.example/CompanyId</c>.</summary>
  public string Uri { get; }

  public ColumnDefinitionAttribute(string uri)
  {
    Uri = uri;
  }
}
