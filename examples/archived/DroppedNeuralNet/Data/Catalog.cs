using Flowthru.Core.Data;
using Flowthru.Core.Data.Storage;

namespace DroppedNeuralNet.Data;

/// <summary>
/// Data catalog for the DroppedNeuralNet pipeline.
/// Tracks layer pieces through progressive enrichment: raw blobs → classified layers →
/// legal pairings → validated permutation solution.
/// </summary>
/// <remarks>
/// Items bind relative paths, resolved against the data root that
/// <c>Program.cs</c> registers with <c>UseDataRoot</c>.
/// </remarks>
public partial class Catalog : CatalogAbstract
{
  /// <param name="piecesDirectory">
  /// Absolute path of the directory holding the <c>piece_*.pth</c> files;
  /// seeds <see cref="PiecesDirectory"/>.
  /// </param>
  public Catalog(string piecesDirectory)
  {
    PiecesDirectory = new Item<string>(
      "PiecesDirectory",
      new MemoryStorageAdapter<string>(piecesDirectory)
    );
  }
}
