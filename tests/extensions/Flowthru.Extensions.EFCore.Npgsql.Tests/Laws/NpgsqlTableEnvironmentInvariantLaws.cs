using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>
/// Runs <see cref="IEnvironmentInvariantBindingLaws{T}"/> against
/// <see cref="NpgsqlTableBinding{TRow, TContext}"/>. It declares no bulk save,
/// so its arms always report none; describing it opens no connection.
/// </summary>
[LawsSubject(typeof(NpgsqlTableBinding<,>))]
[TestFixture]
public class NpgsqlTableEnvironmentInvariantLaws
  : IEnvironmentInvariantBindingLaws<IEnumerable<TransferRecord>>
{
  protected override IBinding<IEnumerable<TransferRecord>> CreateBinding() =>
    Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b => b.Using<TransferDbContext>().NpgsqlTable())
      .Binding!;

  protected override IBinding<IEnumerable<TransferRecord>>? CreateDifferentBinding() => null;
}
