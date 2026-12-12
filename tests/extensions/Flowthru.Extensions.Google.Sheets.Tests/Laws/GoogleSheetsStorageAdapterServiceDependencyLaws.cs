using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Sheets;
using Flowthru.Data.Storage.Sheets.InMemory;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Extensions.Google.Sheets.Tests.Laws;

/// <summary>
/// Runs <see cref="IHasServiceDependenciesLaws{T}"/> against
/// <see cref="GoogleSheetsStorageAdapter{TRow}"/>, over an in-memory gateway.
/// </summary>
[LawsSubject(typeof(GoogleSheetsStorageAdapter<>))]
[TestFixture]
public class GoogleSheetsStorageAdapterServiceDependencyLaws
  : IHasServiceDependenciesLaws<IEnumerable<GoogleSheetsStorageAdapterWriteTests.Person>>
{
  protected override IStorageAdapter<
    IEnumerable<GoogleSheetsStorageAdapterWriteTests.Person>
  > CreateAdapter() =>
    new GoogleSheetsStorageAdapter<GoogleSheetsStorageAdapterWriteTests.Person>(
      "ss-laws",
      "People",
      new InMemorySheetsGateway()
    );
}
