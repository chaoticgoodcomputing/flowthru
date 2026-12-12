---
status: accepted
contexts:
  - /src/core
exemplars:
  - /src/core/Flowthru.Core.SourceGenerators/Catalog/CatalogItemDocumentation.cs
  - /src/core/Flowthru.Core/Data/Catalog/ItemMetadata.cs
  - /src/core/Flowthru.Core/Data/Schema/FlowthruColumnAttribute.cs
  - /src/core/Flowthru.Core.SourceGenerators/Schema/Column/ColumnDefinitionConflictAnalyzer.cs
---

# Catalog metadata comes from XML doc comments, and authoritative definitions attach to newtypes

ODCS contracts carry more than schema and quality: descriptions, owners, lifecycle status, versions, classification, and `authoritativeDefinitions` that link a dataset or field to a business definition (the link from ODCS to ontologies such as Apache Ossie). Catalog items already have one of these, written where C# developers expect it: the `/// <summary>` doc comment on each catalog property. This ADR decides which metadata Flowthru models, and where it's written, so a later ODCS export has something to export without the catalog growing a governance DSL.

## Decided

- **An item's description is its `/// <summary>`.** The catalog generator ([CatalogPropertyGenerator.cs](/src/core/Flowthru.Core.SourceGenerators/Catalog/CatalogPropertyGenerator.cs)) lifts it into metadata. No new API. A doc comment that isn't well-formed XML is reported (FT1411) rather than silently dropped.
- **Custom item metadata is custom XML doc elements,** such as `/// <classification>internal</classification>`, lifted into `ItemMetadata.CustomProperties` and, once export exists, exported as ODCS `customProperties`. Core gives them no meaning.
- **Owner and tags stay out of core metadata.** Neither is a first-class field, and Core neither requires nor interprets them; a team that wants one writes it as a custom element. This may be revisited later. Conventions such as "every item has an owner" belong to a separate, optional analyzer package, not to Core.
- **Authoritative definitions attach to newtypes.** `[FlowthruColumn]` ([FlowthruColumnAttribute.cs](/src/core/Flowthru.Core/Data/Schema/FlowthruColumnAttribute.cs)) gains a `Definition` property at the newtype's declaration site. Every schema field typed with that newtype (every `CompanyId`, in every layer) inherits the definition, so semantics attach to the concept rather than to each field. Two declarations that give one newtype different definitions are a build error (FT1006).
- **Checks carry only `label`, `id`, `at`, `ttl` and `severity`.** ODCS rule `dimension`, `description` and `businessImpact` aren't modeled: the label is the description, and Flowthru acts on none of the others. Checks get no custom properties for now.
- **No item status.** C#'s `[Obsolete]` on the catalog property covers deprecation, with the build warning it already gives.
- **Versions are deferred to ODCS export,** where the exported contract is versioned.
- **Field-level metadata** (classification, PII, business names) comes later, on the schema record's properties, since schemas are the source of truth for fields.
- **ODCS export is planned, not built.** The design stays export-friendly (stable ids, inspectable bindings, structured dataset metrics); `flowthru contract export` comes later, import after that, with no round-trip promise.

## Public API surface (Flow / Catalog developer)

```csharp
/// <summary>Raw company records.</summary>
/// <classification>internal</classification>
public IItem<IEnumerable<CompanySchema>> Companies => …

public partial record CompanySchema
{
  /// <summary>Unique identifier for the company.</summary>
  [FlowthruColumn(typeof(string), Definition = "https://ontology.example/CompanyId")]
  [SerializedLabel("id")]
  public required CompanyId Id { get; init; }
}
```

## Considered options

- **Attributes for custom metadata** (`[Metadata("owner", "data-platform")]`). Reflectable at runtime, but a second place for documentation-like content when the doc comment is already there.
- **A builder call** (`.Metadata("owner", …)`). Runtime data that could vary by environment, which metadata shouldn't.
- **XML doc elements for definitions** (`/// <definition>…</definition>`). Consistent with custom metadata, but definitions belong to the newtype's identity, which `[FlowthruColumn]` already declares.
- **ODCS's full rule metadata and lifecycle status.** Rejected as governance detail Flowthru doesn't act on.

## Consequences

- **Flow / Catalog developer**: metadata is documentation that's also data. Definitions are written once per concept.
- **Core developer**: the catalog generator reads doc comments (description and custom elements); the column newtype generator carries `Definition` through to metadata.
