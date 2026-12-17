using Flowthru.Data.Catalog;
using SpaceflightsNewTypes.Catalogs._03_Primary.Schemas;

namespace SpaceflightsNewTypes.Catalogs;

/// <summary>
/// Primary data layer: Domain model data.
/// </summary>
public partial class Catalog
{
  /// <summary>Unified model input table combining shuttle, company, and review data.</summary>
  /// <remarks>
  /// In-memory storage rather than Parquet — see <c>Catalog.Intermediate.cs</c> for context
  /// on the Parquet/IScalar gap.
  /// </remarks>
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable").Bind(b => b.Memory()));
}
