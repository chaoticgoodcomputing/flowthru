using Flowthru.Data.Catalog;
using Flowthru.Extensions.Csv.Tests.Fixtures;
using Flowthru.Prelude;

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
