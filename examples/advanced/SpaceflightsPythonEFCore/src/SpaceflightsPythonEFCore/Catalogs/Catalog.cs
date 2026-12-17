using Flowthru.Data.Catalog;
using SpaceflightsPythonEFCore.Flows.DataScience.Schemas;

namespace SpaceflightsPythonEFCore.Catalogs;

/// <summary>
/// Data catalog for the SpaceflightsPythonEFCore pipeline.
/// Combines EFCore storage (DataProcessing and ModelPredictions) with Python-consumed
/// file and memory entries, plus configuration-bound options records that flow into
/// Python steps as catalog inputs (Phase 9 singleton path).
/// </summary>
/// <remarks>
/// The EFCore items take their context from DI (<c>b.Using&lt;SpaceflightsDbContext&gt;()</c>),
/// and <c>Program.cs</c> makes sure the SQLite schema exists, so the catalog takes
/// no constructor arguments.
/// </remarks>
public partial class Catalog : CatalogAbstract
{
  /// <summary>
  /// Train/test split options sourced from
  /// <c>Flowthru:Flows:DataScience:SplitDataOptions</c>. Flows into the
  /// Python <c>split_data</c> step as a JSON scalar.
  /// </summary>
  public IItem<SplitDataOptions> SplitDataOptions =>
    Declare(
      Item.Of<SplitDataOptions>("SplitDataOptions")
        .Check(
          condition: o => o.TestSize is > 0 and < 1,
          label: "test size should be between 0 and 1"
        )
        .Check(condition: o => o.Features.Count > 0, label: "should select at least one feature")
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataScience:SplitDataOptions"))
    );
}
