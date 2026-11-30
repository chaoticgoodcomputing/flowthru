using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.Csv.Tests.Fixtures;
using Flowthru.Prelude;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Extensions.Csv.Tests;

/// <summary>
/// ADR 0011: <c>.Bind(b =&gt; b.Csv().AtPath(…))</c> yields an inspectable CSV
/// binding description; the adapter is built only from the resolved
/// description.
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
      .Bind(b => b.Csv().AtPath("_01_Raw/rows.csv"))
      .Binding!;

    Assert.That(binding.Traits.LossyRoundTrip, Is.True);
    Assert.That(binding.Traits.StagesWrites, Is.True);
    Assert.That(binding.Traits.WriteMode, Is.EqualTo(WriteMode.Overwrite));
  }

  [Test]
  public void Description_ExposesFormatPathAndOptions_WithoutAnAdapter()
  {
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Csv().AtPath("_01_Raw/rows.csv").WithNullValues(["", "NA"]))
      .Binding;

    var csv = (CsvBinding<FlatRow>)binding!;
    Assert.That(csv.Format, Is.EqualTo("csv"));
    Assert.That(csv.Path, Is.EqualTo("_01_Raw/rows.csv"));
    Assert.That(csv.NullValues, Is.EqualTo(new[] { "", "NA" }));
    Assert.That(csv.Values[BindingKeys.Path], Is.EqualTo("_01_Raw/rows.csv"));
  }

  [Test]
  public void ResolvedDescription_ReadsTheFileUnderTheDataRoot()
  {
    File.WriteAllText(Path.Combine(_root, "_01_Raw", "rows.csv"), "Id,Name,Value\n1,alpha,1.5\n");
    var context = new BindingContext(dataRoot: _root);
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Csv().AtPath("_01_Raw/rows.csv"))
      .Binding!;

    var resolved = context.Resolve("Rows", binding);
    var loaded = resolved.CreateAdapter(context).Load().Run().GetAwaiter().GetResult();

    Assert.That(
      ((CsvBinding<FlatRow>)resolved).Path,
      Is.EqualTo(Path.Combine(_root, "_01_Raw/rows.csv"))
    );
    var rows = ((EffResult<IEnumerable<FlatRow>>.Success)loaded).Value.ToList();
    Assert.That(rows, Has.Count.EqualTo(1));
    Assert.That(rows[0].Name, Is.EqualTo("alpha"));
  }

  [Test]
  public void CreateAdapter_WithoutAPath_NamesTheMissingAtPath()
  {
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows").Bind(b => b.Csv()).Binding!;

    Assert.That(
      () => binding.CreateAdapter(BindingContext.Empty),
      Throws.InvalidOperationException.With.Message.Contain("AtPath")
    );
  }

  [Test]
  public void NullValues_AreDescribedAsAConfigurationArray()
  {
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Csv().AtPath("rows.csv").WithNullValues(["", "NA"]))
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
    var context = new BindingContext(configuration: configuration, dataRoot: _root);
    var binding = Item.Of<IEnumerable<NullableRow>>("Rows")
      .Bind(b => b.Csv().AtPath("_01_Raw/rows.csv"))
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
    var context = new BindingContext(dataRoot: _root);
    var binding = Item.Of<DirectoryOf<IEnumerable<FlatRow>>>("Parts")
      .Bind(b => b.Directory(f => f.Csv().WithNullValues(["NA"])).AtPath("_01_Raw"))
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
}
