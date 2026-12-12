using Flowthru.Data.Catalog;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>Runs <see cref="IByteAddressableBindingLaws"/> against <see cref="LocalMedium"/>.</summary>
[LawsSubject(typeof(LocalMedium))]
[TestFixture]
public class LocalMediumByteAddressableLaws : IByteAddressableBindingLaws
{
  protected override IByteAddressableBinding CreateBinding(string name) =>
    new LocalMedium(Path.Combine(Scratch, "data", $"{name}.bin"));
}
