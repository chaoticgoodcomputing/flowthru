using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using Microsoft.Extensions.Configuration;
using SpaceflightsEFCore.Flows.DataScience.Steps;
using SpaceflightsEFCore.Flows.Reporting.Steps;

namespace SpaceflightsEFCore.Data;

/// <summary>
/// Data catalog for the Spaceflights pipeline, providing access to datasets across all data layers
/// plus configuration-bound option records that flow into steps as ordinary inputs.
/// </summary>
public partial class Catalog : CatalogAbstract
{
  private readonly IConfiguration _configuration;

  /// <summary>
  /// Initializes a new instance of the <see cref="Catalog"/> class. Table
  /// items bind with <c>b.Using&lt;SpaceflightsDbContext&gt;()</c>, which
  /// resolves the context factory registered in <c>Program.cs</c>, so the
  /// catalog doesn't take one.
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
  public IItem<SplitDataStep.ModelOptions> ModelOptions =>
    CreateItem(() =>
      Item.Of<SplitDataStep.ModelOptions>("ModelOptions")
        .FromConfiguration(_configuration)
        .AtSection("Flowthru:Flows:DataScience:ModelOptions")
        .Build());

  /// <summary>Confusion-matrix options sourced from <c>Flowthru:Flows:Reporting:ConfusionMatrixOptions</c>.</summary>
  public IItem<CreateConfusionMatrixStep.Options> ConfusionMatrixOptions =>
    CreateItem(() =>
      Item.Of<CreateConfusionMatrixStep.Options>("ConfusionMatrixOptions")
        .FromConfiguration(_configuration)
        .AtSection("Flowthru:Flows:Reporting:ConfusionMatrixOptions")
        .Build());
}
