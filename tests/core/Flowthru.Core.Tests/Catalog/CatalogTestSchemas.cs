using Flowthru.Data.Schema;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Local JSON schemas shared by the catalog tests. Inline here so
/// the test project remains self-contained — the kits' fixture schemas
/// are excluded from the FP rewrite phase.
/// </summary>
[FlowthruSchema]
public partial record JsonExtSingletonRow
{
  [SerializedLabel("id")]
  public required int Id { get; init; }

  [SerializedLabel("name")]
  public required string Name { get; init; }
}

[FlowthruSchema]
public partial record JsonExtArrayRow
{
  [SerializedLabel("id")]
  public required int Id { get; init; }

  [SerializedLabel("value")]
  public required string Value { get; init; }
}
