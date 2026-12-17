using Flowthru.Data.Catalog;
using Plotly.NET;
using SpaceflightsGQL.Catalogs._08_Reporting.Schemas;

namespace SpaceflightsGQL.Catalogs;

/// <summary>
/// Reporting data layer: Ad hoc descriptive cuts and visualizations.
/// Contains analysis outputs, reports, and visualizations for stakeholders.
/// </summary>
public partial class Catalog
{
  /// <summary>Passenger capacity analysis report grouped by shuttle type.</summary>
  public IItem<IEnumerable<ShuttleCapacityReport>> ShuttleCapacityReport =>
    Declare(
      Item.Of<IEnumerable<ShuttleCapacityReport>>("ShuttleCapacityReport")
        .Check(
          condition: r => r.DuplicateValues(s => s.ShuttleType).MustBe(0),
          label: "shuttle types should be unique"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("08_Reporting/shuttle_capacity_report.json"))
    );

  /// <summary>Shuttle passenger capacity bar chart (in-memory GenericChart).</summary>
  public IItem<GenericChart> ShuttlePassengerCapacityChart =>
    Declare(Item.Of<GenericChart>("ShuttlePassengerCapacityChart").Bind(b => b.Memory()));

  /// <summary>Confusion matrix heatmap (in-memory GenericChart).</summary>
  public IItem<GenericChart> ConfusionMatrixChart =>
    Declare(Item.Of<GenericChart>("ConfusionMatrixChart").Bind(b => b.Memory()));
}
