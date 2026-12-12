using ClosedXML.Excel;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.Excel.Tests.Fixtures;
using Flowthru.Prelude;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Extensions.Excel.Tests;

/// <summary>
/// <c>.Bind(b =&gt; b.Excel().WithSheet(…).AtPath(…))</c> yields an
/// inspectable, read-only Excel binding description whose sheet and null
/// sentinels configuration can override.
/// </summary>
[TestFixture]
[Category("Excel")]
public class ExcelBindingTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-excel-binding-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
    using var workbook = new XLWorkbook();
    WriteSheet(workbook.Worksheets.Add("First"), "first");
    WriteSheet(workbook.Worksheets.Add("Second"), "NA");
    workbook.SaveAs(Path.Combine(_root, "products.xlsx"));
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  [Test]
  public void Format_DeclaresAnOpaqueEncoding()
  {
    var binding =
      (FileBinding<IEnumerable<NullableProductRow>, ExcelFormat<NullableProductRow>, LocalMedium>)
        Item.Of<IEnumerable<NullableProductRow>>("Products")
          .Bind(b => b.Excel().OnLocal(LocalRoot.Data).At("products.xlsx"))
          .Binding!;

    Assert.That(binding.FormatPart.ByteEncoding, Is.EqualTo(new ByteEncoding.Opaque("excel")));
  }

  [Test]
  public void Description_ExposesFormatPathSheetAndNullValues()
  {
    var binding =
      (FileBinding<IEnumerable<NullableProductRow>, ExcelFormat<NullableProductRow>, LocalMedium>)
        Item.Of<IEnumerable<NullableProductRow>>("Products")
          .Bind(b =>
            b.Excel()
              .WithSheet("First")
              .WithNullValues(["NA"])
              .OnLocal(LocalRoot.Data)
              .At("products.xlsx")
          )
          .Binding!;

    Assert.That(binding.Format, Is.EqualTo("excel"));
    Assert.That(binding.MediumPart.Path, Is.EqualTo("products.xlsx"));
    Assert.That(binding.FormatPart.Sheet, Is.EqualTo("First"));
    Assert.That(binding.FormatPart.NullValues, Is.EqualTo(new[] { "NA" }));
    Assert.That(
      binding.Values,
      Is.EquivalentTo(
        new Dictionary<string, string>
        {
          ["Root"] = "Data",
          ["Path"] = "products.xlsx",
          ["Sheet"] = "First",
          ["NullValues:0"] = "NA",
        }
      )
    );
  }

  [Test]
  public void ReadsTheSheetThroughBind()
  {
    var rows = Load(
      new BindingContext().WithRoot(LocalRoot.Data, _root),
      b => b.Excel().WithSheet("First").OnLocal(LocalRoot.Data).At("products.xlsx")
    );

    Assert.That(rows.Single().OptionalName, Is.EqualTo("first"));
  }

  [Test]
  public void ConfiguredSheetAndNullValues_ReachTheAdapter()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Products:Sheet"] = "Second",
          ["Flowthru:Catalog:Products:NullValues:0"] = "NA",
        }
      )
      .Build();

    var rows = Load(
      new BindingContext(configuration: configuration).WithRoot(LocalRoot.Data, _root),
      b => b.Excel().WithSheet("First").OnLocal(LocalRoot.Data).At("products.xlsx")
    );

    Assert.That(rows.Single().OptionalName, Is.Null);
  }

  [Test]
  public void Adapter_IsReadOnly()
  {
    var context = new BindingContext().WithRoot(LocalRoot.Data, _root);
    var binding = Item.Of<IEnumerable<NullableProductRow>>("Products")
      .Bind(b => b.Excel().WithSheet("First").OnLocal(LocalRoot.Data).At("products.xlsx"))
      .Binding!;

    var adapter = context.Resolve("Products", binding).CreateAdapter(context);

    Assert.That(adapter.Traits.CanWrite, Is.False);
  }

  [Test]
  public void TheFormat_NeitherStreamsNorStages()
  {
    var format = typeof(ExcelFormat<NullableProductRow>);

    Assert.That(typeof(IStreamableBinding<NullableProductRow>).IsAssignableFrom(format), Is.False);
    Assert.That(
      typeof(IStagedWriteBinding<IEnumerable<NullableProductRow>>).IsAssignableFrom(format),
      Is.False
    );
    Assert.That(
      typeof(IStreamingSinkBinding<NullableProductRow>).IsAssignableFrom(format),
      Is.False
    );
  }

  [Test]
  public void CreateAdapter_WithoutASheet_NamesTheMissingWithSheet()
  {
    var binding = Item.Of<IEnumerable<NullableProductRow>>("Products")
      .Bind(b => b.Excel().OnLocal(LocalRoot.Data).At("products.xlsx"))
      .Binding!;

    Assert.That(
      () =>
        binding.CreateAdapter(new BindingContext().WithRoot(LocalRoot.Data, Path.GetTempPath())),
      Throws.InvalidOperationException.With.Message.Contain("WithSheet")
    );
  }

  [TestCase("")]
  [TestCase("  ")]
  public void WithSheet_Blank_Throws(string sheet)
  {
    Assert.That(
      () =>
        Item.Of<IEnumerable<NullableProductRow>>("Products")
          .Bind(b => b.Excel().WithSheet(sheet).OnLocal(LocalRoot.Data).At("products.xlsx")),
      Throws.ArgumentException
    );
  }

  [Test]
  public void DirectoryOfExcel_UsesTheXlsxPattern()
  {
    var binding = Item.Of<DirectoryOf<IEnumerable<NullableProductRow>>>("Books")
      .Bind(b => b.Directory(f => f.Excel().WithSheet("First")).OnLocal(LocalRoot.Data).At("books"))
      .Binding!;

    Assert.That(binding.Values["FilePattern"], Is.EqualTo("*.xlsx"));
    Assert.That(binding.Values["Sheet"], Is.EqualTo("First"));
  }

  private static List<NullableProductRow> Load(
    BindingContext context,
    Func<
      BindingBuilder<IEnumerable<NullableProductRow>>,
      IBinding<IEnumerable<NullableProductRow>>
    > bind
  )
  {
    var binding = Item.Of<IEnumerable<NullableProductRow>>("Products").Bind(bind).Binding!;
    var loaded = context
      .Resolve("Products", binding)
      .CreateAdapter(context)
      .Load()
      .Run()
      .GetAwaiter()
      .GetResult();
    Assert.That(
      loaded,
      Is.InstanceOf<EffResult<IEnumerable<NullableProductRow>>.Success>(),
      loaded.ToString()
    );
    return ((EffResult<IEnumerable<NullableProductRow>>.Success)loaded).Value.ToList();
  }

  private static void WriteSheet(IXLWorksheet sheet, string name)
  {
    sheet.Cell(1, 1).Value = "Id";
    sheet.Cell(1, 2).Value = "OptionalName";
    sheet.Cell(1, 3).Value = "OptionalCount";
    sheet.Cell(2, 1).Value = 1;
    sheet.Cell(2, 2).Value = name;
    sheet.Cell(2, 3).Value = 3;
  }

  [Test]
  public void TheExcelFormat_OnlyReads() =>
    // Steps can't write it: FT1425 at build time, FT3013 at pre-flight.
    Assert.That(
      typeof(IWritableFormat).IsAssignableFrom(typeof(ExcelFormat<NullableProductRow>)),
      Is.False
    );
}
