using Flowthru.Data.Catalog;

namespace MnistDistributed.Catalogs;

/// <summary>
/// Catalog for the MnistDistributed example. Two items only — the
/// training config (singleton, configuration-bound) and the trained
/// model (binary blob, on-disk file).
/// </summary>
public partial class Catalog : CatalogAbstract { }
