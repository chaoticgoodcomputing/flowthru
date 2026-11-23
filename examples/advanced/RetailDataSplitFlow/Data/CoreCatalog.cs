using Flowthru.Data.Catalog;

namespace RetailDataMultipipeline.Data;

/// <summary>
/// The shared catalog. Relative paths resolve against the data root that
/// <c>Program.cs</c> registers with <c>UseDataRoot</c>.
/// </summary>
public partial class CoreCatalog : CatalogAbstract { }
