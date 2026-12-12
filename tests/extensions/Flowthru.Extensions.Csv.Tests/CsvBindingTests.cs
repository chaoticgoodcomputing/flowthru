using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.Csv.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Extensions.Csv.Tests;

/// <summary>
/// <c>.Bind(b =&gt; b.Csv().AtPath(…))</c> yields an inspectable file
/// binding: the CSV format on a local medium. The adapter is built only from
/// the resolved description.
/// </summary>
[TestFixture]
[Category("Csv")]
public class CsvBindingTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-csv-binding-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Path.Combine(_root, "_01_Raw"));
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  [Test]
  public void ACsvRoundTrip_IsLossy_AndItsWritesAreStaged()
  {
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/rows.csv"))
      .Binding!;

    Assert.That(binding.Traits.LossyRoundTrip, Is.True);
    // It stages through its halves: a format that stages, on a medium that can hold a stage.
    Assert.That(
      binding,
      Is.InstanceOf<
        IBinding<IEnumerable<FlatRow>, IStagedWriteBinding<IEnumerable<FlatRow>>, IStagingMedium>
      >()
    );
    Assert.That(binding.Traits.WriteMode, Is.EqualTo(WriteMode.Overwrite));
  }

  [Test]
  public void AByteAddressableCsvItem_IsEncodedAsCsv()
  {
    var item = TestItems.Bind(
      Item.Of<IEnumerable<FlatRow>>("Rows")
        .ByteAddressable()
        .Bind(b => b.Csv().AtPath(Path.Combine(_root, "rows.csv")))
    );

    Assert.That(item.InPlace().ByteEncoding, Is.EqualTo(new ByteEncoding.Csv()));
  }

  [Test]
  public void Description_ExposesFormatPathAndOptions_WithoutAnAdapter()
  {
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Csv().WithNullValues(["", "NA"]).OnLocal(LocalRoot.Data).At("_01_Raw/rows.csv"))
      .Binding;

    var csv = (FileBinding<IEnumerable<FlatRow>, CsvFormat<FlatRow>, LocalMedium>)binding!;
    Assert.That(csv.Format, Is.EqualTo("csv"));
    Assert.That(csv.MediumPart.Path, Is.EqualTo("_01_Raw/rows.csv"));
    Assert.That(csv.FormatPart.NullValues, Is.EqualTo(new[] { "", "NA" }));
    Assert.That(csv.Values[BindingKeys.Path], Is.EqualTo("_01_Raw/rows.csv"));
  }

  [Test]
  public void TheFormat_StreamsReadsAndStagesWrites_ButDoesNotStreamWrites()
  {
    var format = typeof(CsvFormat<FlatRow>);

    Assert.That(typeof(IStreamableBinding<FlatRow>).IsAssignableFrom(format));
    Assert.That(typeof(IStagedWriteBinding<IEnumerable<FlatRow>>).IsAssignableFrom(format));
    Assert.That(typeof(IStreamingSinkBinding<FlatRow>).IsAssignableFrom(format), Is.False);
  }

  [Test]
  public async Task AStreamableItem_StreamsTheFilesRows()
  {
    File.WriteAllText(
      Path.Combine(_root, "_01_Raw", "rows.csv"),
      "Id,Name,Value\n1,alpha,1.5\n2,beta,2.5\n"
    );
    var rows = TestItems.Bind(
      Item.Of<IEnumerable<FlatRow>>("Rows")
        .Streamable()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/rows.csv")),
      new BindingContext().WithRoot(LocalRoot.Data, _root)
    );

    var loaded = await rows.AsStream().Load().Run();
    var source = ((EffResult<FlowSource<FlatRow>>.Success)loaded).Value;
    var streamed = await source.Compile().ToList().Run();

    var names = ((EffResult<IReadOnlyList<FlatRow>>.Success)streamed).Value.Select(r => r.Name);
    Assert.That(names, Is.EqualTo(new[] { "alpha", "beta" }));
  }

  [Test]
  public void ResolvedDescription_ReadsTheFileUnderItsRoot()
  {
    File.WriteAllText(Path.Combine(_root, "_01_Raw", "rows.csv"), "Id,Name,Value\n1,alpha,1.5\n");
    var context = new BindingContext().WithRoot(LocalRoot.Data, _root);
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/rows.csv"))
      .Binding!;

    var resolved = context.Resolve("Rows", binding);
    var loaded = resolved.CreateAdapter(context).Load().Run().GetAwaiter().GetResult();

    var medium = (
      (FileBinding<IEnumerable<FlatRow>, CsvFormat<FlatRow>, LocalMedium>)resolved
    ).MediumPart;
    Assert.That(medium.Root, Is.EqualTo(LocalRoot.Data));
    Assert.That(medium.Path, Is.EqualTo("_01_Raw/rows.csv"));
    var rows = ((EffResult<IEnumerable<FlatRow>>.Success)loaded).Value.ToList();
    Assert.That(rows, Has.Count.EqualTo(1));
    Assert.That(rows[0].Name, Is.EqualTo("alpha"));
  }

  [Test]
  public void NullValues_AreDescribedAsAConfigurationArray()
  {
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Csv().WithNullValues(["", "NA"]).OnLocal(LocalRoot.Data).At("rows.csv"))
      .Binding!;

    Assert.That(binding.Values["NullValues:0"], Is.EqualTo(""));
    Assert.That(binding.Values["NullValues:1"], Is.EqualTo("NA"));
  }

  [Test]
  public void ConfiguredNullValues_ReachTheAdapter()
  {
    File.WriteAllText(
      Path.Combine(_root, "_01_Raw", "rows.csv"),
      "id,nullable_name,non_nullable_name,nullable_value\n1,NA,x,-\n"
    );
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Rows:NullValues:0"] = "NA",
          ["Flowthru:Catalog:Rows:NullValues:1"] = "-",
        }
      )
      .Build();
    var context = new BindingContext(configuration: configuration).WithRoot(LocalRoot.Data, _root);
    var binding = Item.Of<IEnumerable<NullableRow>>("Rows")
      .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/rows.csv"))
      .Binding!;

    var loaded = context
      .Resolve("Rows", binding)
      .CreateAdapter(context)
      .Load()
      .Run()
      .GetAwaiter()
      .GetResult();

    var row = ((EffResult<IEnumerable<NullableRow>>.Success)loaded).Value.Single();
    Assert.That(row.NullableName, Is.Null);
    Assert.That(row.NullableValue, Is.Null);
  }

  [Test]
  public void DirectoryOfCsv_ReadsEveryFileWithTheFileOptions()
  {
    File.WriteAllText(Path.Combine(_root, "_01_Raw", "a.csv"), "Id,Name,Value\n1,alpha,1.5\n");
    File.WriteAllText(Path.Combine(_root, "_01_Raw", "b.csv"), "Id,Name,Value\n2,beta,2.5\n");
    var context = new BindingContext().WithRoot(LocalRoot.Data, _root);
    var binding = Item.Of<DirectoryOf<IEnumerable<FlatRow>>>("Parts")
      .Bind(b =>
        b.Directory(f => f.Csv().WithNullValues(["NA"])).OnLocal(LocalRoot.Data).At("_01_Raw")
      )
      .Binding!;

    Assert.That(binding.Values["FilePattern"], Is.EqualTo("*.csv"));
    Assert.That(binding.Values["NullValues:0"], Is.EqualTo("NA"));
    var loaded = context
      .Resolve("Parts", binding)
      .CreateAdapter(context)
      .Load()
      .Run()
      .GetAwaiter()
      .GetResult();

    var names = ((EffResult<DirectoryOf<IEnumerable<FlatRow>>>.Success)loaded)
      .Value.Values.SelectMany(rows => rows)
      .Select(r => r.Name)
      .Order();
    Assert.That(names, Is.EqualTo(new[] { "alpha", "beta" }));
  }

  [TestCase("")]
  [TestCase("   ")]
  public void AtPath_Blank_Throws(string path)
  {
    Assert.That(
      () => Item.Of<IEnumerable<FlatRow>>("Rows").Bind(b => b.Csv().AtPath(path)),
      Throws.ArgumentException
    );
  }

  [Test]
  public void TheCsvFormat_CanBeWritten() =>
    Assert.That(typeof(IWritableFormat).IsAssignableFrom(typeof(CsvFormat<FlatRow>)), Is.True);
}
