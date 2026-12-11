using Flowthru.Data.Catalog;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>Runs <see cref="IStageableBindingLaws{TSelf}"/> against <see cref="LocalMedium"/>.</summary>
[TestFixture]
public class LocalMediumStageableLaws : IStageableBindingLaws<LocalMedium>
{
  protected override IStageableBinding<LocalMedium> CreateSubject() =>
    new LocalMedium(Path.Combine(Scratch, "data", "orders.csv"));
}

/// <summary>Runs <see cref="IInPlacePublishBindingLaws"/> against <see cref="LocalMedium"/>.</summary>
[TestFixture]
public class LocalMediumInPlacePublishLaws : IInPlacePublishBindingLaws
{
  protected override IInPlacePublishBinding CreateBinding() =>
    new LocalMedium(Path.Combine(Scratch, "data", "orders.csv"));
}
