using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>
/// Runs <see cref="IHasServiceDependenciesLaws{T}"/> against
/// <see cref="NpgsqlCopyStorageAdapter{T}"/>, over a connection string that
/// is never opened: building the adapter and reading its dependencies is
/// zero-I/O.
/// </summary>
[LawsSubject(typeof(NpgsqlCopyStorageAdapter<>))]
[TestFixture]
public class NpgsqlCopyStorageAdapterServiceDependencyLaws
  : IHasServiceDependenciesLaws<IEnumerable<TransferRecord>>
{
  private const string OfflineConnectionString =
    "Host=localhost;Port=1;Database=flowthru_offline;Username=nobody;Password=nothing";

  protected override IStorageAdapter<IEnumerable<TransferRecord>> CreateAdapter() =>
    new NpgsqlCopyStorageAdapter<TransferRecord>(
      () =>
        new TransferDbContext(
          new DbContextOptionsBuilder<TransferDbContext>()
            .UseNpgsql(OfflineConnectionString)
            .Options
        )
    );
}
