using System.Diagnostics.CodeAnalysis;

namespace Flowthru.State;

/// <summary>
/// What <see cref="RecordedMetadataStore.LoadAsync"/> found where a catalog's
/// recorded metadata is stored. A run uses a <see cref="Missing"/> or
/// <see cref="Current"/> document. An <see cref="Older"/> one waits for
/// <c>flowthru migrate</c>; a <see cref="Newer"/> or <see cref="Unreadable"/>
/// one is refused. Nothing writes over a document a run can't use.
/// </summary>
public abstract record RecordedMetadataLoad
{
  private RecordedMetadataLoad() { }

  /// <summary>No document is stored yet: the run starts from an empty one.</summary>
  public sealed record Missing : RecordedMetadataLoad;

  /// <summary>A document at <see cref="RecordedMetadataSchema.CurrentVersion"/>.</summary>
  /// <param name="Metadata">The stored document.</param>
  public sealed record Current(RecordedMetadata Metadata) : RecordedMetadataLoad;

  /// <summary>
  /// A document at an older schema version. It holds durable state, so it is
  /// not discarded: <c>flowthru migrate</c> upgrades it.
  /// </summary>
  /// <param name="FoundVersion">The stored document's schema version.</param>
  /// <param name="Location">Where it's stored.</param>
  public sealed record Older(int FoundVersion, string Location) : RecordedMetadataLoad;

  /// <summary>A document a newer Flowthru wrote. Refused.</summary>
  /// <param name="FoundVersion">The stored document's schema version.</param>
  /// <param name="Location">Where it's stored.</param>
  public sealed record Newer(int FoundVersion, string Location) : RecordedMetadataLoad;

  /// <summary>
  /// A document that couldn't be read: corrupt, truncated, carrying no schema
  /// version, or on storage that failed. Refused.
  /// </summary>
  /// <param name="Detail">Why it couldn't be read.</param>
  /// <param name="Location">Where it's stored.</param>
  public sealed record Unreadable(string Detail, string Location) : RecordedMetadataLoad;

  /// <summary>
  /// The case a stored document at <paramref name="foundVersion"/> falls in,
  /// for a Flowthru that reads <paramref name="currentVersion"/>.
  /// </summary>
  public static RecordedMetadataLoad Classify(
    int foundVersion,
    int currentVersion,
    string location,
    RecordedMetadata metadata
  ) =>
    foundVersion switch
    {
      < 1 => new Unreadable("it has no schema version", location),
      _ when foundVersion == currentVersion => new Current(metadata),
      _ when foundVersion > currentVersion => new Newer(foundVersion, location),
      _ => new Older(foundVersion, location),
    };

  /// <summary>
  /// The document a run starts from: the stored one when current, an empty
  /// one when missing. <c>false</c> when the document can't be used.
  /// </summary>
  public bool TryGetMetadata([NotNullWhen(true)] out RecordedMetadata? metadata)
  {
    switch (this)
    {
      case Current current:
        metadata = current.Metadata;
        return true;
      case Missing:
        metadata = RecordedMetadata.Empty;
        return true;
      case Older:
      case Newer:
      case Unreadable:
        metadata = null;
        return false;
      default:
        throw new InvalidOperationException("Unreachable: RecordedMetadataLoad is a closed sum");
    }
  }
}
