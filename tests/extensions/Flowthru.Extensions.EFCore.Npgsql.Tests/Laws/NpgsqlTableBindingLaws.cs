using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="NpgsqlTableBinding{TRow, TContext}"/>,
/// a store that fills both halves, including its streaming batch size option.
/// </summary>
[TestFixture]
public class NpgsqlTableBindingLaws : IBindingLaws<IEnumerable<TransferRecord>>
{
  protected override IBinding<IEnumerable<TransferRecord>> CreateBinding() =>
    Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b => b.Using<TransferDbContext>().NpgsqlTable())
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      ["AllowEmpty"] = "true",
      [NpgsqlTableBinding<TransferRecord, TransferDbContext>.StreamingBatchSizeKey] = "123",
    };
}
