using Flowthru.Data.Catalog;
using Plotly.NET;
using SpaceflightsStagingSchema.Data._08_Reporting.Schemas;

namespace SpaceflightsStagingSchema.Data;

public partial class ProductionCatalog
{
  /// <summary>Passenger capacity report grouped by shuttle type (filesystem JSON).</summary>
  public IItem<IEnumerable<ShuttleCapacityReport>> ShuttleCapacityReport =>
    Declare(
      Item.Of<IEnumerable<ShuttleCapacityReport>>("ShuttleCapacityReport")
        .Bind(b =>
          b.Json().OnLocal(LocalRoot.Data).At("_08_Reporting/Datasets/shuttle_capacity_report.json")
        )
    );

  /// <summary>Confusion matrix heatmap (in-memory chart object).</summary>
  public IItem<GenericChart> ConfusionMatrixChart =>
    Declare(Item.Of<GenericChart>("ConfusionMatrixChart").Bind(b => b.Memory()));

  /// <summary>Passenger capacity bar chart (in-memory chart object).</summary>
  public IItem<GenericChart> ShuttlePassengerCapacityChart =>
    Declare(Item.Of<GenericChart>("ShuttlePassengerCapacityChart").Bind(b => b.Memory()));
}
