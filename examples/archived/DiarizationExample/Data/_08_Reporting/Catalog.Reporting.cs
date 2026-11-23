using Flowthru.Core.Data;

namespace DiarizationExample.Data;

public partial class Catalog
{
  /// <summary>
  /// Rendered transcripts (one Markdown file per clip) suitable for review.
  /// </summary>
  public IItem<DirectoryOf<byte[]>> RenderedTranscripts =>
    Declare(
      Item.Of<DirectoryOf<byte[]>>("RenderedTranscripts")
        .Bind(b =>
          b.Directory(f => f.Binary())
            .AtPath("_08_Reporting/transcripts")
            .WithFilePattern("*.md")
        )
    );
}
