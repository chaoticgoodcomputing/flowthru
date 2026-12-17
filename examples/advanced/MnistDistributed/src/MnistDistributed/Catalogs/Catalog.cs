using Flowthru.Data.Catalog;

namespace MnistDistributed.Catalogs;

/// <summary>
/// Catalog for the MnistDistributed example. Three items: the
/// training config (singleton, configuration-bound), and the trained
/// model and the verification result (binary blobs, on-disk files).
/// </summary>
public partial class Catalog : CatalogAbstract { }
