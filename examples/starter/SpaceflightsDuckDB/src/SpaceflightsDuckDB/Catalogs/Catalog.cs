using Flowthru.Data.Catalog;

namespace SpaceflightsDuckDB.Catalogs;

/// <summary>
/// Data catalog for the Spaceflights DuckDB pipeline, providing access to datasets
/// across the data categories the project uses.
/// </summary>
/// <remarks>
/// The Items the engine-side SQL steps read and write are ordinary Parquet Items —
/// nothing on the Catalog is DuckDB-specific. Swapping a step between C# and SQL
/// never touches this class.
/// </remarks>
public partial class Catalog : CatalogAbstract { }
