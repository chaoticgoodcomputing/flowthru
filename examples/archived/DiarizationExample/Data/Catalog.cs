using Flowthru.Core.Data;

namespace DiarizationExample.Data;

/// <summary>
/// Data catalog for the Diarization pipeline. Inputs are batch audio files
/// (one <see cref="DirectoryOf{T}"/> of <c>byte[]</c>); intermediate and output
/// items are flat row schemas keyed by <c>clip_id</c> (= the source file path).
/// </summary>
/// <remarks>
/// Items bind relative paths, resolved against the data root that
/// <c>Program.cs</c> registers with <c>UseDataRoot</c>.
/// </remarks>
public partial class Catalog : CatalogAbstract { }
