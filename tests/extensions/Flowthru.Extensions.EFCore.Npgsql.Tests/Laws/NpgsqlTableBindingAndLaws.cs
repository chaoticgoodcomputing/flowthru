using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>Runs <see cref="IAndLaws"/> against <see cref="NpgsqlTableBinding{TRow, TContext}"/>.</summary>
[LawsSubject(typeof(NpgsqlTableBinding<,>))]
[TestFixture]
public class NpgsqlTableBindingAndLaws : IAndLaws
{
  protected override object CreateSubject() =>
    Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b => b.Using<TransferDbContext>().NpgsqlTable())
      .Binding!;
}
