using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Xml;

namespace Flowthru.Data.Catalog;

/// <summary>
/// XML binding description: one XML document holds one
/// <typeparamref name="T"/>. Built with <c>.Bind(b =&gt; b.Xml().AtPath(…))</c>;
/// inspecting it performs no I/O.
/// </summary>
/// <remarks>
/// <see cref="FileBinding{T, TSelf}.Path"/> is configurable as
/// <c>Flowthru:Catalog:&lt;Label&gt;:Path</c>. XML items are
/// filesystem-only; a path that resolves elsewhere fails when the adapter is
/// built.
/// </remarks>
public sealed record XmlBinding<T> : FileBinding<T, XmlBinding<T>>
  where T : notnull, IStructuredSerializable
{
  internal XmlBinding() { }

  /// <inheritdoc/>
  public override string Format => "xml";

  /// <inheritdoc/>
  /// <remarks>XML stores every value as text, so null and empty can read back alike. So <c>Auto</c> checks also run after write (ADR 0013).</remarks>
  protected override bool LossyRoundTrip => true;

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.xml";

  /// <inheritdoc/>
  public override IStorageAdapter<T> CreateAdapterForFile(string filePath, BindingContext context)
  {
    var medium = ResolveMedium(filePath, context);
    if (medium is not FileStorageMedium fileMedium)
    {
      throw new InvalidOperationException(
        $"Xml path '{filePath}' resolves to a non-filesystem medium "
          + $"({medium.GetType().Name}). The XML extension is document-mode "
          + "and only supports filesystem-backed resources today."
      );
    }
    return new SingletonXmlAdapter<T>(fileMedium.FilePath);
  }
}
