using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using Microsoft.Extensions.Configuration;
using SpaceflightsGQL.Flows.DataScience.Steps;
using SpaceflightsGQL.Flows.Reporting.Steps;
using SpaceflightsGQL.Infra.GqlClient;

namespace SpaceflightsGQL.Data;

/// <summary>
/// Data catalog for the Spaceflights GQL pipeline, providing access to datasets across all data layers
/// plus configuration-bound option records that flow into steps as ordinary inputs.
/// </summary>
public partial class Catalog : CatalogAbstract
{
  private readonly IConfiguration _configuration;

  /// <summary>
  /// Initializes a new instance of the <see cref="Catalog"/> class.
  /// </summary>
  /// <param name="configuration">
  /// The host's <see cref="IConfiguration"/>, sourced from <c>appsettings.json</c>.
  /// Option records are bound from the <c>Flowthru:Flows:*</c> sections via
  /// <see cref="ConfigurationItem{T}"/> so a change in the file invalidates the
  /// affected downstream cache automatically.
  /// </param>
  public Catalog(IConfiguration configuration)
  {
    _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
  }

  /// <summary>Train/test split options sourced from <c>Flowthru:Flows:DataScience:ModelOptions</c>.</summary>
  // Configuration-backed items have no `.Bind(b => …)` form yet, so this one
  // still uses CreateItem and the FromConfiguration builder.
  public IItem<SplitDataStep.ModelOptions> ModelOptions =>
    CreateItem(
      () =>
        Item.Of<SplitDataStep.ModelOptions>("ModelOptions")
          .FromConfiguration(_configuration)
          .AtSection("Flowthru:Flows:DataScience:ModelOptions")
          .Build()
    );

  /// <summary>Confusion-matrix options sourced from <c>Flowthru:Flows:Reporting:ConfusionMatrixOptions</c>.</summary>
  // Configuration-backed items have no `.Bind(b => …)` form yet, so this one
  // still uses CreateItem and the FromConfiguration builder.
  public IItem<CreateConfusionMatrixStep.Options> ConfusionMatrixOptions =>
    CreateItem(
      () =>
        Item.Of<CreateConfusionMatrixStep.Options>("ConfusionMatrixOptions")
          .FromConfiguration(_configuration)
          .AtSection("Flowthru:Flows:Reporting:ConfusionMatrixOptions")
          .Build()
    );
}
