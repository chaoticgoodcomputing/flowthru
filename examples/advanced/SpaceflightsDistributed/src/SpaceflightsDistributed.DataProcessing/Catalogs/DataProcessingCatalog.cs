using Flowthru.Data.Catalog;

namespace SpaceflightsDistributed.DataProcessing.Catalogs;

/// <summary>
/// Data catalog for the DataProcessing pipeline library.
/// Owns all raw, intermediate, and primary data layers for the Spaceflights domain.
/// Its items are on <c>LocalRoot.Data</c>, which the host binds with
/// <c>BindRoot</c>.
/// </summary>
public partial class DataProcessingCatalog : CatalogAbstract { }
