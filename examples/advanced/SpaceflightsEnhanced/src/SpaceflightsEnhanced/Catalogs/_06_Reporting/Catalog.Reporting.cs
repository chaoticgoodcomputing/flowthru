using Flowthru.Data.Catalog;
using Plotly.NET;
using SpaceflightsEnhanced.Catalogs._06_Reporting.Schemas;

namespace SpaceflightsEnhanced.Catalogs;

public partial class Catalog
{
  /// <summary>Cross-validation results with R² distribution analysis.</summary>
  public IItem<CrossValidationResults> CrossValidationResults =>
    Declare(
      Item.Of<CrossValidationResults>("CrossValidationResults")
        .Check(
          condition: c => c.FoldMetrics.Count == c.NumFolds,
          label: "every fold should have a result"
        )
        .Check(
          condition: c => c.FoldMetrics.All(f => f.R2Score <= 1),
          label: "fold r2 scores should be at most 1"
        )
        .Bind(b =>
          b.Json().OnLocal(LocalRoot.Data).At("06_Reporting/cross_validation_results.json")
        )
    );

  /// <summary>Cross-validation summary report in Markdown format.</summary>
  public IItem<string> CrossValidationReport =>
    Declare(
      Item.Of<string>("CrossValidationReport")
        .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("06_Reporting/cross_validation_report.md"))
    );

  /// <summary>Shuttle passenger capacity bar chart (in-memory GenericChart).</summary>
  public IItem<GenericChart> ShuttlePassengerCapacityChart =>
    Declare(Item.Of<GenericChart>("ShuttlePassengerCapacityChart").Bind(b => b.Memory()));

  /// <summary>Shuttle passenger capacity visualization (Plotly JSON).</summary>
  public IItem<string> ShuttlePassengerCapacityPlot =>
    Declare(
      Item.Of<string>("ShuttlePassengerCapacityPlot")
        .Bind(b =>
          b.Text().OnLocal(LocalRoot.Data).At("06_Reporting/shuttle_passenger_capacity_plot.json")
        )
    );

  /// <summary>Confusion matrix heatmap (in-memory GenericChart).</summary>
  public IItem<GenericChart> ConfusionMatrixChart =>
    Declare(Item.Of<GenericChart>("ConfusionMatrixChart").Bind(b => b.Memory()));

  /// <summary>Confusion matrix heatmap visualization (Plotly JSON).</summary>
  public IItem<string> ConfusionMatrixPlot =>
    Declare(
      Item.Of<string>("ConfusionMatrixPlot")
        .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("06_Reporting/confusion_matrix_plot.json"))
    );

  /// <summary>Cross-validation visualization chart (in-memory GenericChart).</summary>
  public IItem<GenericChart> CrossValidationChart =>
    Declare(Item.Of<GenericChart>("CrossValidationChart").Bind(b => b.Memory()));

  /// <summary>Cross-validation visualization (Plotly JSON).</summary>
  public IItem<string> CrossValidationPlot =>
    Declare(
      Item.Of<string>("CrossValidationPlot")
        .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("06_Reporting/cross_validation_plot.json"))
    );

  /// <summary>Prediction scatter plot chart (in-memory GenericChart).</summary>
  public IItem<GenericChart> PredictionScatterChart =>
    Declare(Item.Of<GenericChart>("PredictionScatterChart").Bind(b => b.Memory()));

  /// <summary>Prediction scatter plot visualization (Plotly JSON).</summary>
  public IItem<string> PredictionScatterPlot =>
    Declare(
      Item.Of<string>("PredictionScatterPlot")
        .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("06_Reporting/prediction_scatter_plot.json"))
    );
}
