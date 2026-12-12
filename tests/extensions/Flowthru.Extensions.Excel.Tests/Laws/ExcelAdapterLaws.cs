using System.Text.Json;
using ClosedXML.Excel;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.Excel.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Extensions.Excel.Tests.Laws;

/// <summary>Writes .xlsx fixtures for the laws, via ClosedXML.</summary>
internal static class Workbooks
{
  public const string Sheet = "Data";

  public static byte[] Create(IReadOnlyList<string> headers, IEnumerable<object?[]> rows)
  {
    using var workbook = new XLWorkbook();
    var ws = workbook.Worksheets.Add(Sheet);
    for (var col = 0; col < headers.Count; col++)
      ws.Cell(1, col + 1).Value = headers[col];
    var row = 2;
    foreach (var values in rows)
    {
      for (var col = 0; col < values.Length; col++)
        ws.Cell(row, col + 1).Value = XLCellValue.FromObject(values[col]);
      row++;
    }
    using var stream = new MemoryStream();
    workbook.SaveAs(stream);
    return stream.ToArray();
  }

  /// <summary>The adapter an Excel binding builds over the file at <paramref name="path"/>.</summary>
  public static IStorageAdapter<IEnumerable<TRow>> Adapter<TRow>(string path)
    where TRow : notnull,
      Flowthru.Data.Schema.IFlatSchema,
      Flowthru.Data.Schema.ITextSerializable =>
    Item.Of<IEnumerable<TRow>>("Rows")
      .Bind(b => b.Excel().WithSheet(Sheet).AtPath(path))
      .Binding!.CreateAdapter(BindingContext.Empty.ForItem("Rows"));
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against the (read-only) adapter
/// an Excel binding builds. The well-formed workbook already holds
/// <see cref="SampleData"/>; a missing file is the missing source.
/// </summary>
[LawsSubject(typeof(ExcelFormat<>))]
[TestFixture]
[Category("Excel")]
public class ExcelStorageAdapterLaws : IStorageAdapterLaws<IEnumerable<ProductRow>>
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-excel-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  protected override IStorageAdapter<IEnumerable<ProductRow>> CreateWellFormed()
  {
    var path = Path.Combine(_root, $"products-{Guid.NewGuid():N}.xlsx");
    File.WriteAllBytes(
      path,
      Workbooks.Create(
        ["Id", "Name", "Price"],
        SampleData.Select(p => new object?[] { p.Id, p.Name, p.Price })
      )
    );
    return Workbooks.Adapter<ProductRow>(path);
  }

  protected override IStorageAdapter<IEnumerable<ProductRow>> CreateMissingSource() =>
    Workbooks.Adapter<ProductRow>(Path.Combine(_root, "missing.xlsx"));

  protected override IEnumerable<ProductRow> SampleData { get; } =
    [
      new()
      {
        Id = 1,
        Name = "widget",
        Price = 9.5,
      },
      new()
      {
        Id = 2,
        Name = "gadget",
        Price = 12,
      },
    ];
}

/// <summary>
/// Runs <see cref="IProbeSampleLaws{TContainer}"/> against the adapter an
/// Excel binding builds: each JSON fixture becomes a one-row sheet whose
/// header row is the fixture's field names.
/// </summary>
[Category("Excel")]
public sealed class ExcelProbeSampleLaws : IProbeSampleLaws<IEnumerable<ProbeSampleKitRow>>
{
  protected override Task<byte[]> ProjectJsonPayloadAsync(string jsonPayload)
  {
    using var doc = JsonDocument.Parse(jsonPayload);
    var properties = doc.RootElement.EnumerateObject().ToList();
    return Task.FromResult(
      Workbooks.Create(
        properties.Select(p => p.Name).ToList(),
        [properties.Select(p => Cell(p.Value)).ToArray()]
      )
    );
  }

  private static object? Cell(JsonElement value) =>
    value.ValueKind switch
    {
      JsonValueKind.Number => value.GetDouble(),
      JsonValueKind.True => true,
      JsonValueKind.False => false,
      JsonValueKind.Null => null,
      _ => value.GetString(),
    };

  protected override IStorageAdapter<IEnumerable<ProbeSampleKitRow>> CreateAdapter(
    string filePath
  ) => Workbooks.Adapter<ProbeSampleKitRow>(filePath);

  protected override string FileExtension => ".xlsx";
}
