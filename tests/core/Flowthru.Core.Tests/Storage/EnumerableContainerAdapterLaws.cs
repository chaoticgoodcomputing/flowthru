using Flowthru.Data.Storage;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Core.Tests.Storage;

/// <summary>Runs <see cref="IContainerAdapterLaws{TContainer, TRow}"/> against <see cref="EnumerableContainerAdapter{T}"/>.</summary>
[LawsSubject(typeof(EnumerableContainerAdapter<>))]
[TestFixture]
public class EnumerableContainerAdapterLaws : IContainerAdapterLaws<IEnumerable<TestRow>, TestRow>
{
  protected override IContainerAdapter<IEnumerable<TestRow>, TestRow> CreateAdapter() =>
    new EnumerableContainerAdapter<TestRow>();

  protected override IReadOnlyList<TestRow> Rows { get; } =
    [
      new TestRow { Id = 3, Name = "gamma" },
      new TestRow { Id = 1, Name = "alpha" },
      new TestRow { Id = 2, Name = "beta" },
    ];
}
