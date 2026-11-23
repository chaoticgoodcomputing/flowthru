using Flowthru.Data.Catalog;

namespace Minimal.Data;

/// <summary>
/// Data catalog providing access to all datasets in the pipeline.
/// </summary>
/// <remarks>
/// Each item says where it's stored with <c>.Bind(b =&gt; …)</c>. Relative
/// paths resolve against the data root registered in <c>Program.cs</c> with
/// <c>UseDataRoot(…)</c>, so the catalog takes no constructor arguments.
/// </remarks>
public partial class Catalog : CatalogAbstract { }
