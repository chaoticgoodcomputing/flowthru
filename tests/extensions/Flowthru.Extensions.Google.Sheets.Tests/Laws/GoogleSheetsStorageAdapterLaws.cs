using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Sheets;
using Flowthru.Data.Storage.Sheets.InMemory;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Extensions.Google.Sheets.Tests.Laws;

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against
/// <see cref="GoogleSheetsStorageAdapter{TRow}"/> over the offline
/// <see cref="InMemorySheetsGateway"/>. The well-formed adapter targets a
/// reachable spreadsheet (its first save creates the table); a spreadsheet with
/// no such table is the missing source.
/// </summary>
[LawsSubject(typeof(GoogleSheetsStorageAdapter<>))]
[TestFixture]
public class GoogleSheetsStorageAdapterLaws
  : IStorageAdapterLaws<IEnumerable<GoogleSheetsStorageAdapterLaws.Pet>>
{
  private const string SpreadsheetId = "ss-laws";

  public sealed class Pet : IFlatSchema
  {
    public string Name { get; set; } = string.Empty;
    public int Age { get; set; }
    public bool Vaccinated { get; set; }
    public DateTime AdoptedOn { get; set; }
    public string? Nickname { get; set; }
  }

  private static IStorageAdapter<IEnumerable<Pet>> Create()
  {
    var gateway = new InMemorySheetsGateway();
    gateway.RegisterSpreadsheet(SpreadsheetId);
    return new GoogleSheetsStorageAdapter<Pet>(SpreadsheetId, "Pets", gateway);
  }

  protected override IStorageAdapter<IEnumerable<Pet>> CreateWellFormed() => Create();

  protected override IStorageAdapter<IEnumerable<Pet>> CreateMissingSource() => Create();

  protected override IEnumerable<Pet> SampleData { get; } =
    [
      new()
      {
        Name = "Biscuit",
        Age = 4,
        Vaccinated = true,
        AdoptedOn = new DateTime(2022, 3, 1, 10, 0, 0),
        Nickname = "Bis",
      },
      new()
      {
        Name = "Mochi",
        Age = 1,
        Vaccinated = false,
        AdoptedOn = new DateTime(2025, 11, 20, 0, 0, 0),
      },
    ];

  protected override IEqualityComparer<IEnumerable<Pet>>? Comparer { get; } = new PetsComparer();

  private sealed class PetsComparer : IEqualityComparer<IEnumerable<Pet>>
  {
    private static (string, int, bool, DateTime, string?) Key(Pet p) =>
      (p.Name, p.Age, p.Vaccinated, p.AdoptedOn, p.Nickname);

    public bool Equals(IEnumerable<Pet>? x, IEnumerable<Pet>? y) =>
      x is not null && y is not null && x.Select(Key).SequenceEqual(y.Select(Key));

    public int GetHashCode(IEnumerable<Pet> obj) => obj.Count();
  }
}
