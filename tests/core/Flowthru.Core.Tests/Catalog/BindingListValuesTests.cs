using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// List-valued binding options use .NET configuration-array keys,
/// <c>&lt;Key&gt;:0</c>, <c>&lt;Key&gt;:1</c>, … A configured list replaces the
/// code's list as a whole.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class BindingListValuesTests
{
  [Test]
  public void List_IsDescribedAsIndexedKeys()
  {
    var binding = new FakeListBinding(["", "NA"]);

    Assert.That(
      binding.Values,
      Is.EquivalentTo(
        new Dictionary<string, string> { ["NullValues:0"] = "", ["NullValues:1"] = "NA" }
      )
    );
  }

  [Test]
  public void ConfiguredList_ReplacesTheCodeListWhole()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Rows:NullValues:0"] = "NULL" }
      )
      .Build();
    var context = new BindingContext(configuration: configuration);

    var resolved = (FakeListBinding)
      context.Resolve<string>("Rows", new FakeListBinding(["", "NA", "N/A"]));

    Assert.That(resolved.NullValues, Is.EqualTo(new[] { "NULL" }));
  }

  [Test]
  public void ConfiguredList_FromJsonArray_KeepsItsOrder()
  {
    var json = """
      { "Flowthru": { "Catalog": { "Rows": { "NullValues": ["", "NA", "-"] } } } }
      """;
    using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
    var configuration = new ConfigurationBuilder().AddJsonStream(stream).Build();
    var context = new BindingContext(configuration: configuration);

    var resolved = (FakeListBinding)context.Resolve<string>("Rows", new FakeListBinding(null));

    Assert.That(resolved.NullValues, Is.EqualTo(new[] { "", "NA", "-" }));
  }

  [TestCase(true)]
  [TestCase(false)]
  public void ConfiguredSingleValue_IsAOneElementList(bool codeHasAList)
  {
    string[]? codeList = codeHasAList ? ["", "NA", "N/A"] : null;
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Rows:NullValues"] = "NULL" }
      )
      .Build();
    var context = new BindingContext(configuration: configuration);

    var resolved = (FakeListBinding)context.Resolve<string>("Rows", new FakeListBinding(codeList));

    Assert.That(resolved.NullValues, Is.EqualTo(new[] { "NULL" }));
  }

  [Test]
  public void NoConfiguredList_KeepsTheCodeList()
  {
    var context = new BindingContext(configuration: new ConfigurationBuilder().Build());

    var resolved = (FakeListBinding)context.Resolve<string>("Rows", new FakeListBinding(["NA"]));

    Assert.That(resolved.NullValues, Is.EqualTo(new[] { "NA" }));
  }

  [Test]
  public void GetList_OrdersByIndexNotByKeyText()
  {
    var values = new Dictionary<string, string>();
    for (var i = 0; i < 12; i++)
      values[$"K:{i}"] = i.ToString();

    Assert.That(
      BindingValues.GetList(values, "K"),
      Is.EqualTo(Enumerable.Range(0, 12).Select(i => i.ToString()))
    );
  }

  [Test]
  public void GetList_Absent_IsNull()
  {
    Assert.That(BindingValues.GetList(new Dictionary<string, string>(), "K"), Is.Null);
  }

  private sealed record FakeListBinding(IReadOnlyList<string>? NullValues) : IBinding<string>
  {
    public IReadOnlyList<global::Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];
    public global::Flowthru.Data.Quality.StructuralChecks<string> StructuralChecks =>
      global::Flowthru.Data.Quality.StructuralChecks<string>.Standard;
    public global::Flowthru.Data.Catalog.BindingTraits Traits =>
      global::Flowthru.Data.Catalog.BindingTraits.Default;

    public string Format => "fake";

    public IReadOnlyDictionary<string, string> Values =>
      NullValues is null
        ? new Dictionary<string, string>()
        : BindingValues.List("NullValues", NullValues).ToDictionary();

    public IReadOnlyList<string> AcceptedKeys => ["NullValues"];

    public IBinding<string> WithValues(IReadOnlyDictionary<string, string> values) =>
      this with
      {
        NullValues = BindingValues.GetList(values, "NullValues") ?? NullValues,
      };

    public IStorageAdapter<string> CreateAdapter(BindingContext context) =>
      throw new InvalidOperationException("Inspection must not construct an adapter.");
  }
}
