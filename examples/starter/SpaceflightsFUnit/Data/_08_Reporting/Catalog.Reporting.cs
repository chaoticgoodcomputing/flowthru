using Flowthru.Data.Catalog;
using Plotly.NET;
using SpaceflightsFUnit.Data._08_Reporting.Schemas;

namespace SpaceflightsFUnit.Data;

// PROTOTYPE — does not compile. See /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.

/// <summary>
/// Reporting data layer: Ad hoc descriptive cuts and visualizations.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<ShuttleCapacityReport>> ShuttleCapacityReport =>
    Declare(Item.Of<IEnumerable<ShuttleCapacityReport>>("ShuttleCapacityReport")
      .Bind(b => b.Json().AtPath("_08_Reporting/Datasets/shuttle_capacity_report.json")));

  // Charts are final outputs that nothing in the run reads, so the implicit
  // in-memory binding (for intermediates only) doesn't apply. They're bound
  // to memory explicitly, which is what the vanilla starter does.
  public IItem<GenericChart> ShuttlePassengerCapacityChart =>
    Declare(Item.Of<GenericChart>("ShuttlePassengerCapacityChart")
      .Bind(b => b.Memory()));

  public IItem<GenericChart> ConfusionMatrixChart =>
    Declare(Item.Of<GenericChart>("ConfusionMatrixChart")
      .Bind(b => b.Memory()));
}
