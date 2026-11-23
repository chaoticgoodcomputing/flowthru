using Flowthru.Core.Data;

namespace DiarizationExample.Data;

public partial class Catalog
{
  /// <summary>
  /// Audio normalized to 16kHz mono PCM (WAV bytes). Both Whisper and pyannote
  /// expect this format; doing the transcode once here means downstream steps
  /// can run in parallel without each redoing the same work.
  /// </summary>
  public IItem<DirectoryOf<byte[]>> NormalizedAudio =>
    Declare(
      Item.Of<DirectoryOf<byte[]>>("NormalizedAudio")
        .Bind(b =>
          b.Directory(f => f.Binary())
            .AtPath("_02_Intermediate/normalized")
            .WithFilePattern("*.wav")
        )
    );
}
