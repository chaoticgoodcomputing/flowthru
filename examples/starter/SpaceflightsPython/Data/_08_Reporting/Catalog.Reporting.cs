using Flowthru.Data.Catalog;

namespace SpaceflightsPython.Data;

/// <summary>
/// Reporting data layer: Ad hoc descriptive cuts and visualizations.
/// </summary>
public partial class Catalog
{
  public IItem<string> CapacityPlotExpress =>
    Declare(
      Item.Of<string>("CapacityPlotExpress")
        .Bind(b =>
          b.Text()
            .OnLocal(LocalRoot.Data)
            .At("_08_Reporting/Datasets/shuttle_passenger_capacity_plot_exp.json")
        )
    );

  public IItem<string> CapacityPlotGraphObj =>
    Declare(
      Item.Of<string>("CapacityPlotGraphObj")
        .Bind(b =>
          b.Text()
            .OnLocal(LocalRoot.Data)
            .At("_08_Reporting/Datasets/shuttle_passenger_capacity_plot_go.json")
        )
    );

  public IItem<byte[]> ConfusionMatrix =>
    Declare(
      Item.Of<byte[]>("ConfusionMatrix")
        .Bind(b =>
          b.Binary().OnLocal(LocalRoot.Data).At("_08_Reporting/Images/confusion_matrix.png")
        )
    );
}
