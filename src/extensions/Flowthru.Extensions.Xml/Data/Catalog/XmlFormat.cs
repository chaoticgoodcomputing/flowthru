using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Xml;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The XML format: one XML document holds one <typeparamref name="T"/>.
/// Built with <c>.Bind(b =&gt; b.Xml().AtPath(…))</c>; inspecting it performs
/// no I/O. A document is read and written whole, so the format neither
/// streams nor stages.
/// </summary>
/// <remarks>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c> by the location's
/// keys (<c>Path</c> for a local file).
/// </remarks>
public sealed record XmlFormat<T> : FileFormat<T, XmlFormat<T>>
  where T : notnull, IStructuredSerializable
{
  internal XmlFormat() { }

  /// <inheritdoc/>
  protected override XmlFormat<T> Self => this;

  /// <inheritdoc/>
  public override string Format => "xml";

  /// <inheritdoc/>
  /// <remarks>XML stores every value as text, so null and empty can read back alike. So <c>Auto</c> checks also run after write.</remarks>
  protected override bool LossyRoundTrip => true;

  /// <inheritdoc/>
  /// <remarks>The document is written whole, directly.</remarks>
  protected override bool StagesWrites => false;

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.xml";

  /// <inheritdoc/>
  public override IStorageAdapter<T> CreateAdapter(IStorageMedium medium, BindingContext context) =>
    new SingletonXmlAdapter<T>(medium);
}
