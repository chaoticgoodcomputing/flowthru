using Flowthru.Data.Catalog;

namespace Minimal.Data;

/// <summary>
/// Data catalog providing access to all datasets in the pipeline.
/// </summary>
/// <remarks>
/// Each item says where it's stored with <c>.Bind(b =&gt; …)</c>. A local
/// item names its root (<c>.OnLocal(LocalRoot.Data).At(…)</c>), and
/// <c>Program.cs</c> binds that root to a directory with <c>BindRoot(…)</c>,
/// so the catalog takes no constructor arguments.
/// </remarks>
public partial class Catalog : CatalogAbstract { }
