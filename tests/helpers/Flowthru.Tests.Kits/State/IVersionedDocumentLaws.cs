using System.Text.Json.Nodes;
using Flowthru.State;

namespace Flowthru.Tests.Kits.State;

/// <summary>
/// Laws every <see cref="IVersionedDocument"/> must satisfy: it names the
/// document, where it's stored and the version it's at; reading what's not
/// there gives <c>null</c>; and what's written reads back whole, replacing
/// what was there, with neither side keeping hold of the caller's JSON.
/// </summary>
/// <remarks>
/// That a write is whole or not at all (staged or atomic) is part of the
/// contract the laws can't observe without breaking the storage mid-write;
/// an implementation keeps it all the same.
/// </remarks>
[LawsFor(typeof(IVersionedDocument))]
public abstract class IVersionedDocumentLaws
{
  /// <summary>
  /// A fresh document. Every call within a law is over the same storage,
  /// which holds nothing when the law starts.
  /// </summary>
  protected abstract IVersionedDocument CreateDocument();

  /// <summary>
  /// A document at <see cref="IVersionedDocument.CurrentVersion"/>, its
  /// <c>SchemaVersion</c> property set. Each read returns a fresh copy.
  /// </summary>
  protected abstract JsonObject SampleDocument { get; }

  /// <summary>
  /// Another document at the current version, sharing none of
  /// <see cref="SampleDocument"/>'s properties but <c>SchemaVersion</c>.
  /// Each read returns a fresh copy.
  /// </summary>
  protected abstract JsonObject OtherDocument { get; }

  /// <summary>The document, its location and its version are named.</summary>
  [Test]
  public void TheDocumentIsNamedLaw()
  {
    var document = CreateDocument();

    Assert.That(document.Document, Is.Not.Null.And.Not.Empty.And.Not.WhiteSpace);
    Assert.That(document.Location, Is.Not.Null.And.Not.Empty.And.Not.WhiteSpace);
    Assert.That(document.CurrentVersion, Is.GreaterThanOrEqualTo(1));
  }

  /// <summary>The sample documents are at the current version, as the laws need.</summary>
  [Test]
  public void TheSamplesAreAtTheCurrentVersionLaw()
  {
    var current = CreateDocument().CurrentVersion;

    Assert.That(SampleDocument["SchemaVersion"]?.GetValue<int>(), Is.EqualTo(current));
    Assert.That(OtherDocument["SchemaVersion"]?.GetValue<int>(), Is.EqualTo(current));
  }

  /// <summary>Reading when nothing is stored gives <c>null</c>.</summary>
  [Test]
  public async Task ReadingNothingStoredGivesNullLaw() =>
    Assert.That(await CreateDocument().ReadAsync(CancellationToken.None), Is.Null);

  /// <summary>A written document reads back as written.</summary>
  [Test]
  public async Task AWrittenDocumentReadsBackLaw()
  {
    var document = CreateDocument();

    await document.WriteAsync(SampleDocument, CancellationToken.None);

    AssertHolds(await document.ReadAsync(CancellationToken.None), SampleDocument);
  }

  /// <summary>A write replaces the whole stored document: nothing of the old one stays.</summary>
  [Test]
  public async Task WritingReplacesTheWholeDocumentLaw()
  {
    var document = CreateDocument();

    await document.WriteAsync(SampleDocument, CancellationToken.None);
    await document.WriteAsync(OtherDocument, CancellationToken.None);

    AssertHolds(await document.ReadAsync(CancellationToken.None), OtherDocument);
  }

  /// <summary>What's written is stored, not referenced: changing the caller's JSON afterwards changes nothing.</summary>
  [Test]
  public async Task AWriteDoesNotHoldTheCallersJsonLaw()
  {
    var document = CreateDocument();
    var written = SampleDocument;

    await document.WriteAsync(written, CancellationToken.None);
    written["kit-scribble"] = true;

    AssertHolds(await document.ReadAsync(CancellationToken.None), SampleDocument);
  }

  /// <summary>What's read is the caller's: changing it changes nothing stored.</summary>
  [Test]
  public async Task AReadGivesTheCallerItsOwnJsonLaw()
  {
    var document = CreateDocument();
    await document.WriteAsync(SampleDocument, CancellationToken.None);

    var read = await document.ReadAsync(CancellationToken.None);
    read!["kit-scribble"] = true;

    AssertHolds(await document.ReadAsync(CancellationToken.None), SampleDocument);
  }

  /// <summary>Another instance over the same storage reads what one wrote.</summary>
  [Test]
  public async Task AWriteIsDurableAcrossInstancesLaw()
  {
    await CreateDocument().WriteAsync(SampleDocument, CancellationToken.None);

    AssertHolds(await CreateDocument().ReadAsync(CancellationToken.None), SampleDocument);
  }

  private static void AssertHolds(JsonObject? read, JsonObject expected) =>
    Assert.That(
      JsonNode.DeepEquals(read, expected),
      Is.True,
      () => $"read {read}, expected {expected}"
    );
}
