using Flowthru.Data.Catalog;
using Plotly.NET;
using SpaceflightsHybridCatalog.Data._08_Reporting.Schemas;

namespace SpaceflightsHybridCatalog.Data;

// PROTOTYPE — does not compile. See /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.

/// <summary>
/// Reporting layer: a JSON report and in-memory charts in every environment.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<ShuttleCapacityReport>> ShuttleCapacityReport =>
    Declare(Item.Of<IEnumerable<ShuttleCapacityReport>>("ShuttleCapacityReport")
      .Bind(b => b.Json().AtPath("_08_Reporting/Datasets/shuttle_capacity_report.json")));

  public IItem<GenericChart> ShuttlePassengerCapacityChart =>
    Declare(Item.Of<GenericChart>("ShuttlePassengerCapacityChart")
      .Bind(b => b.Memory()));

  public IItem<GenericChart> ConfusionMatrixChart =>
    Declare(Item.Of<GenericChart>("ConfusionMatrixChart")
      .Bind(b => b.Memory()));
}
