using DiarizationExample.Data._04_Feature.Schemas;
using Flowthru.Core.Data;

namespace DiarizationExample.Data;

public partial class Catalog
{
  /// <summary>
  /// Transcript segments joined to diarization turns by maximal time-overlap.
  /// Each row carries text + speaker_id + clip_id + timestamps — the canonical
  /// "speaker-attributed transcript" output.
  /// </summary>
  public IItem<IEnumerable<AttributedSegmentSchema>> AttributedTranscript =>
    Declare(
      Item.Of<IEnumerable<AttributedSegmentSchema>>("AttributedTranscript")
        .Bind(b => b.Parquet().AtPath("_04_Feature/attributed_transcript.parquet"))
    );
}
