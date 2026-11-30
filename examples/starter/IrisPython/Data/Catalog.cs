using Flowthru.Data.Catalog;
using IrisPython.Flows.DataEngineering.Schemas;

namespace IrisPython.Data;

/// <summary>
/// Data catalog for the Iris pipeline. Exposes the raw/intermediate
/// CSV datasets plus configuration-bound options records that flow
/// into Python steps as catalog inputs (Phase 9 singleton path).
/// </summary>
public partial class Catalog : CatalogAbstract
{
  /// <summary>
  /// Train/test split options sourced from
  /// <c>Flowthru:Flows:DataEngineering:SplitDataOptions</c>. Flows
  /// into the Python <c>split_data</c> step as a JSON scalar.
  /// </summary>
  public IItem<SplitDataOptions> SplitDataOptions =>
    Declare(
      Item.Of<SplitDataOptions>("SplitDataOptions")
        .CheckExists()
        .Bind(b =>
          b.FromConfiguration().AtSection("Flowthru:Flows:DataEngineering:SplitDataOptions")
        )
    );
}
