using Flowthru.Data.Catalog;
using Plotly.NET;
using SpaceflightsStagingSchema.Catalogs._08_Reporting.Schemas;

namespace SpaceflightsStagingSchema.Catalogs;

public partial class ProductionCatalog
{
  /// <summary>Passenger capacity report grouped by shuttle type (filesystem JSON).</summary>
  public IItem<IEnumerable<ShuttleCapacityReport>> ShuttleCapacityReport =>
    Declare(
      Item.Of<IEnumerable<ShuttleCapacityReport>>("ShuttleCapacityReport")
        .Check(
          condition: r => r.DuplicateValues(s => s.ShuttleType).MustBe(0),
          label: "shuttle types should be unique"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("08_Reporting/shuttle_capacity_report.json"))
    );

  /// <summary>Confusion matrix heatmap (in-memory chart object).</summary>
  public IItem<GenericChart> ConfusionMatrixChart =>
    Declare(Item.Of<GenericChart>("ConfusionMatrixChart").Bind(b => b.Memory()));

  /// <summary>Passenger capacity bar chart (in-memory chart object).</summary>
  public IItem<GenericChart> ShuttlePassengerCapacityChart =>
    Declare(Item.Of<GenericChart>("ShuttlePassengerCapacityChart").Bind(b => b.Memory()));
}
