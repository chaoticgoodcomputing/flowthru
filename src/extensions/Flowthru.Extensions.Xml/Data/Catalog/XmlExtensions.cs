using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Xml;

namespace Flowthru.Data.Catalog;

/// <summary>
/// XML format entry point: <c>.Bind(b =&gt; b.Xml().OnLocal(…).At(…))</c> binds an
/// item to one XML document. Directory-of-XML items use
/// <c>b.Directory(f =&gt; f.Xml())</c>.
/// </summary>
public static class XmlExtensions
{
  /// <summary>
  /// Bind the item to an XML document: <c>.Bind(b =&gt; b.Xml().OnLocal(…).At(…))</c>.
  /// </summary>
  public static XmlFormat<T> Xml<T>(this BindingBuilder<T> builder)
    where T : notnull, IStructuredSerializable => new();
}
