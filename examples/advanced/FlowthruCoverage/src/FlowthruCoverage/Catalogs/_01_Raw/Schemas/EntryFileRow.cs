using Flowthru.Data.Schema;

namespace FlowthruCoverage.Catalogs._01_Raw.Schemas;

/// <summary>
/// One file one staged report covers (<c>entry_files.csv</c>), with the file's
/// content in the tree the entry's run measured and in the staged tree. A file
/// that changed since the run is dropped from that entry's facts; its facts
/// for every other file describe exactly the staged content.
/// </summary>
[FlowthruSchema]
public partial record EntryFileRow
{
  /// <summary>The entry (test project or example).</summary>
  public required string Entry { get; init; }

  /// <summary>The run the entry came from.</summary>
  public required string RunId { get; init; }

  /// <summary>Repo-relative path of the file.</summary>
  public required string RepoPath { get; init; }

  /// <summary>The file's git blob id in the tree the entry's run measured ("" if absent).</summary>
  public required string EntryBlob { get; init; }

  /// <summary>The file's git blob id in the staged tree ("" if absent).</summary>
  public required string StagedBlob { get; init; }

  /// <summary>Whether the entry's facts for this file are dropped, because the file changed since its run.</summary>
  public required bool Dropped { get; init; }

  /// <summary>How many lines of the file the report instruments.</summary>
  public required int InstrumentedLines { get; init; }

  /// <summary>A digest of the instrumented line numbers: equal sets, equal digests.</summary>
  public required string LinesDigest { get; init; }

  /// <summary>
  /// <see cref="LinesDigest"/> of the newest entry that counts this file (not
  /// dropped). One build instruments a file one way, so every counted row of
  /// the file must equal it.
  /// </summary>
  public required string ReferenceLinesDigest { get; init; }
}
