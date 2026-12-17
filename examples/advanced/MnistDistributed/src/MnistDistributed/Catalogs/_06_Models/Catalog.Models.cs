using Flowthru.Data.Catalog;

namespace MnistDistributed.Catalogs;

public partial class Catalog
{
  /// <summary>
  /// Trained model weights as a pickled blob. Only rank 0 of the
  /// distributed training step writes here; ranks 1+ exit without
  /// returning anything to the Flowthru protocol.
  /// </summary>
  public IItem<byte[]> ModelWeights =>
    Declare(
      Item.Of<byte[]>("ModelWeights")
        .Check(condition: IsPickle, label: "should be rank 0's pickled weights")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("06_Models/model.pkl"))
    );

  /// <summary>
  /// Verification output from a second distributed step — a pickled
  /// dict of (rank, forward-pass-checksum) pairs. Exists primarily
  /// to exercise multi-invoke through one TorchrunLauncher-backed
  /// executor; the trained model from step 1 is the input here, so
  /// the DAG runs step 2 after step 1 via the same executor's worker
  /// pool.
  /// </summary>
  public IItem<byte[]> VerificationOutput =>
    Declare(
      Item.Of<byte[]>("VerificationOutput")
        .Check(condition: IsPickle, label: "should be rank 0's pickled result")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("06_Models/verification.pkl"))
    );

  /// <summary>
  /// Whether the bytes are framed like a pickle: a protocol marker, then a
  /// final stop opcode. Every other rank returns empty bytes, so this fails if
  /// one of those ever reaches the catalog. The content isn't unpickled.
  /// </summary>
  private static bool IsPickle(byte[] blob) => blob is [0x80, .., (byte)'.'];
}
