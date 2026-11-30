using Flowthru.Data.Catalog;
using Flowthru.Extensions.Xml.Tests.Fixtures;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Xml.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="XmlBinding{T}"/>,
/// pointed at a file that doesn't exist yet.
/// </summary>
[TestFixture]
public class XmlBindingLaws : IBindingLaws<XmlTestItem>
{
  protected override IBinding<XmlTestItem> CreateBinding() =>
    Item.Of<XmlTestItem>("Manifest")
      .Bind(b => b.Xml().AtPath(Path.Combine(Scratch, "missing", "manifest.xml")))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "manifest.xml"),
    };
}
