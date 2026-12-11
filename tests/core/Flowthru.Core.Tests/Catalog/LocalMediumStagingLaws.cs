using Flowthru.Data.Catalog;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>Runs <see cref="IStageableBindingLaws{T}"/> against <see cref="LocalMedium"/>.</summary>
[TestFixture]
public class LocalMediumStageableLaws
  : IStageableBindingLaws<IEnumerable<LocalMediumStageableLaws.Row>>
{
  public sealed record Row(int Id) : Flowthru.Data.Schema.IStructuredSerializable;

  protected override IBinding<IEnumerable<Row>> CreateBinding() =>
    BindingBuilder<IEnumerable<Row>>
      .Instance.Json()
      .AtPath(Path.Combine(Scratch, "data", "orders.json"));
}

/// <summary>Runs <see cref="IInPlacePublishBindingLaws"/> against <see cref="LocalMedium"/>.</summary>
[TestFixture]
public class LocalMediumInPlacePublishLaws : IInPlacePublishBindingLaws
{
  protected override IInPlacePublishBinding CreateBinding() =>
    new LocalMedium(Path.Combine(Scratch, "data", "orders.csv"));
}
