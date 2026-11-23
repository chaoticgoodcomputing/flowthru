using Flowthru.Data.Catalog;

namespace SpaceflightsDistributed.DataProcessing.Data;

/// <summary>
/// Data catalog for the DataProcessing pipeline library.
/// Owns all raw, intermediate, and primary data layers for the Spaceflights domain.
/// Relative paths resolve against the data root the host registers with
/// <c>UseDataRoot</c>.
/// </summary>
public partial class DataProcessingCatalog : CatalogAbstract { }
