using Flowthru.Data.Catalog;

namespace RetailDataMultipipeline.Catalogs;

/// <summary>
/// The shared catalog. Its items are on <c>LocalRoot.Data</c>, which
/// <c>Program.cs</c> binds with <c>BindRoot</c>.
/// </summary>
public partial class CoreCatalog : CatalogAbstract { }
