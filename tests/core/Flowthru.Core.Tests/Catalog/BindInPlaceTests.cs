using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Single environment: an item declares its binding in place with
/// <c>.Bind(b => …)</c>, and the binding is an inspectable description rather
/// than a live adapter.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class BindInPlaceTests
{
  [Test]
  public void ItemOf_ReturnsTheSingleEnvironmentAnchor()
  {
    ItemAnchor<int, SingleEnvironment> anchor = Item.Of<int>("Answer");

    Assert.That(anchor.Label, Is.EqualTo("Answer"));
  }

  [Test]
  public void Bind_Memory_IsDescribedWithoutAnAdapter()
  {
    var anchor = Item.Of<int>("Answer").Bind(b => b.Memory());

    Assert.That(anchor.Binding, Is.Not.Null);
    Assert.That(anchor.Binding!.Format, Is.EqualTo("memory"));
    Assert.That(anchor.Binding.Values, Is.Empty);
  }

  [Test]
  public void NoBind_LeavesTheBindingUnset()
  {
    Assert.That(Item.Of<int>("Answer").Binding, Is.Null);
  }

  // ── Resolution: configuration overrides and roots ──────────────────────

  [Test]
  public void Resolve_ConfigurationKeyOverridesTheCodeLiteral()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Companies:Path"] = "/srv/override/companies.dat",
          ["Flowthru:Catalog:Companies:Sheet"] = "Second",
          ["Flowthru:Catalog:Other:Path"] = "/srv/not-mine.dat",
        }
      )
      .Build();
    var context = new BindingContext(configuration: configuration);
    var binding = Item.Of<string>("Companies")
      .Bind(b => new FakeFileBinding("_01_Raw/companies.dat", "First"))
      .Binding!;

    var resolved = context.Resolve("Companies", binding);

    Assert.That(resolved.Values["Path"], Is.EqualTo("/srv/override/companies.dat"));
    Assert.That(resolved.Values["Sheet"], Is.EqualTo("Second"));
    Assert.That(
      binding.Values["Path"],
      Is.EqualTo("_01_Raw/companies.dat"),
      "Descriptions are immutable."
    );
  }

  [Test]
  public void Resolve_WithoutAnOverride_KeepsTheCodeLiteral()
  {
    var context = new BindingContext(configuration: new ConfigurationBuilder().Build());
    var binding = new FakeFileBinding("/data/companies.dat", "First");

    var resolved = context.Resolve("Companies", binding);

    Assert.That(resolved.Values["Path"], Is.EqualTo("/data/companies.dat"));
    Assert.That(resolved.Values["Sheet"], Is.EqualTo("First"));
  }

  [Test]
  public void Resolve_KeepsALocalPathUnderItsRoot_AndResolvePathJoinsThem()
  {
    var root = Path.Combine(Path.GetTempPath(), "flowthru-data-root");
    var context = new BindingContext().WithRoot(LocalRoot.Data, root);
    var binding = BindingBuilder<string>
      .Instance.Text()
      .OnLocal(LocalRoot.Data)
      .At("_01_Raw/companies.dat");

    var resolved = context.Resolve("Companies", binding);

    Assert.That(resolved.Values["Root"], Is.EqualTo("Data"));
    Assert.That(resolved.Values["Path"], Is.EqualTo("_01_Raw/companies.dat"));
    Assert.That(
      context.ResolvePath(LocalRoot.Data, resolved.Values["Path"]),
      Is.EqualTo(Path.Combine(root, "_01_Raw/companies.dat"))
    );
  }

  [TestCase("/absolute/companies.dat")]
  [TestCase("https://example.com/companies.dat")]
  public void Resolve_AbsolutePathOrUri_IsUntouched(string path)
  {
    var context = new BindingContext().WithRoot(LocalRoot.Data, "/data-root");

    var resolved = context.Resolve("Companies", new FakeFileBinding(path, "First"));

    Assert.That(resolved.Values["Path"], Is.EqualTo(path));
  }

  [Test]
  public void Resolve_AnOverriddenPath_StaysUnderTheItemsRoot()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Companies:Path"] = "elsewhere.dat" }
      )
      .Build();
    var context = new BindingContext(configuration: configuration).WithRoot(
      LocalRoot.Data,
      "/data-root"
    );

    var resolved = context.Resolve(
      "Companies",
      BindingBuilder<string>.Instance.Text().OnLocal(LocalRoot.Data).At("companies.dat")
    );

    Assert.That(resolved.Values["Root"], Is.EqualTo("Data"));
    Assert.That(
      context.ResolvePath(LocalRoot.Data, resolved.Values["Path"]),
      Is.EqualTo(Path.Combine("/data-root", "elsewhere.dat"))
    );
  }

  /// <summary>
  /// A stand-in for a format extension's description: one path, one option.
  /// </summary>
  private sealed record FakeFileBinding(string Path, string Sheet) : IBinding<string>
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
      new Dictionary<string, string> { ["Path"] = Path, ["Sheet"] = Sheet };

    public IReadOnlyList<string> AcceptedKeys => ["Path", "Sheet"];

    public IBinding<string> WithValues(IReadOnlyDictionary<string, string> values) =>
      this with
      {
        Path = values.GetValueOrDefault("Path", Path),
        Sheet = values.GetValueOrDefault("Sheet", Sheet),
      };

    public IStorageAdapter<string> CreateAdapter(BindingContext context) =>
      throw new InvalidOperationException("Inspection must not construct an adapter.");
  }
}
