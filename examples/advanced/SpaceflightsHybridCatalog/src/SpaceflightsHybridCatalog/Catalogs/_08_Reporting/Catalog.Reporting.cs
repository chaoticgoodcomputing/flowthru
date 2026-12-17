using Flowthru.Data.Catalog;
using Plotly.NET;
using SpaceflightsHybridCatalog.Catalogs._08_Reporting.Schemas;

namespace SpaceflightsHybridCatalog.Catalogs;

/// <summary>
/// Reporting layer: a JSON report and in-memory charts in every environment.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<ShuttleCapacityReport>> ShuttleCapacityReport =>
    Declare(
      Item.Of<IEnumerable<ShuttleCapacityReport>>("ShuttleCapacityReport")
        .Check(
          condition: r => r.DuplicateValues(s => s.ShuttleType).MustBe(0),
          label: "shuttle types should be unique"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("08_Reporting/shuttle_capacity_report.json"))
    );

  public IItem<GenericChart> ShuttlePassengerCapacityChart =>
    Declare(Item.Of<GenericChart>("ShuttlePassengerCapacityChart").Bind(b => b.Memory()));

  public IItem<GenericChart> ConfusionMatrixChart =>
    Declare(Item.Of<GenericChart>("ConfusionMatrixChart").Bind(b => b.Memory()));
}
