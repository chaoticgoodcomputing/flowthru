using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Core.Tests.Storage;

/// <summary>A user-style stored document: positional, with defaulted extras.</summary>
[FlowthruSchema]
public sealed partial record RunSettings(string Name)
{
  public IReadOnlyList<string> Tags { get; init; } = [];
  public int Retries { get; init; } = 3;
}

/// <summary>
/// A key missing from stored JSON reads as the schema's declared
/// <c>{ get; init; } = …</c> default, not null or zero, for a schema built
/// without a parameterless constructor.
/// </summary>
[TestFixture]
public class SchemaDefaultsJsonTests
{
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-defaults-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_dir))
      Directory.Delete(_dir, recursive: true);
  }

  [Test]
  public async Task AMissingKey_ReadsAsTheDeclaredDefault()
  {
    var path = Path.Combine(_dir, "settings.json");
    File.WriteAllText(path, """{ "Name": "nightly" }""");

    var loaded = await new SingletonJsonAdapter<RunSettings>(path).Load().Run();

    var settings = ((EffResult<RunSettings>.Success)loaded).Value;
    Assert.That(settings.Name, Is.EqualTo("nightly"));
    Assert.That(settings.Tags, Is.Not.Null.And.Empty);
    Assert.That(settings.Retries, Is.EqualTo(3));
  }

  [Test]
  public async Task APresentKey_StillOverridesTheDefault()
  {
    var path = Path.Combine(_dir, "settings.json");
    File.WriteAllText(path, """{ "Name": "nightly", "Tags": ["a"], "Retries": 0 }""");

    var loaded = await new SingletonJsonAdapter<RunSettings>(path).Load().Run();

    var settings = ((EffResult<RunSettings>.Success)loaded).Value;
    Assert.That(settings.Tags, Is.EqualTo(new[] { "a" }));
    Assert.That(settings.Retries, Is.EqualTo(0));
  }
}
