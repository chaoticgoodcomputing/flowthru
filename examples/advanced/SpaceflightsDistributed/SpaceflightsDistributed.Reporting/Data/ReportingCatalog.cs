using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using Microsoft.Extensions.Configuration;
using SpaceflightsDistributed.Reporting.Flows.Reporting.Steps;

namespace SpaceflightsDistributed.Reporting.Data;

/// <summary>
/// Data catalog for the Reporting pipeline library.
/// Owns reporting outputs — capacity reports and visualization charts —
/// plus configuration-bound option records that flow into steps as
/// ordinary inputs.
/// </summary>
public partial class ReportingCatalog : CatalogAbstract
{
  private readonly IConfiguration _configuration;

  public ReportingCatalog(IConfiguration configuration)
  {
    _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
  }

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
