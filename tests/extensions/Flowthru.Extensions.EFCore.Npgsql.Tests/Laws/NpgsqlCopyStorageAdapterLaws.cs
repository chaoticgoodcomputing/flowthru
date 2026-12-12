using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Laws;

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against
/// <see cref="NpgsqlCopyStorageAdapter{T}"/>, each adapter over its own fresh
/// PostgreSQL database. An empty table is the missing source.
/// </summary>
[LawsSubject(typeof(NpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlCopyStorageAdapterLaws : IStorageAdapterLaws<IEnumerable<TransferRecord>>
{
  private StagingServer _server = null!;

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  private IStorageAdapter<IEnumerable<TransferRecord>> Create()
  {
    var factory = _server.CreateDatabaseAsync().GetAwaiter().GetResult();
    return new NpgsqlCopyStorageAdapter<TransferRecord>(() => factory.CreateDbContext());
  }

  protected override IStorageAdapter<IEnumerable<TransferRecord>> CreateWellFormed() => Create();

  protected override IStorageAdapter<IEnumerable<TransferRecord>> CreateMissingSource() => Create();

  protected override ValidationErrorType MissingSourceErrorType => ValidationErrorType.EmptyDataset;

  protected override IEnumerable<TransferRecord> SampleData { get; } =
    [
      new()
      {
        Id = 1,
        Name = "one",
        Amount = 1.5,
        Active = true,
      },
      new()
      {
        Id = 2,
        Name = "two",
        Amount = -2,
        Active = false,
      },
    ];
}
