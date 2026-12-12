using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using Flowthru.Data.Storage;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Core.Tests.Storage;

/// <summary>Runs <see cref="IStorageAdapterLaws{T}"/> against <see cref="BinaryFileStorageAdapter"/>.</summary>
[LawsSubject(typeof(BinaryFileStorageAdapter))]
[TestFixture]
public class BinaryFileStorageAdapterLaws : IStorageAdapterLaws<byte[]>
{
  private readonly TempDirectory _dir = new();

  [SetUp]
  public void SetUp() => _dir.Create();

  [TearDown]
  public void TearDown() => _dir.Delete();

  protected override IStorageAdapter<byte[]> CreateWellFormed() =>
    new BinaryFileStorageAdapter(_dir.Fresh(".bin"));

  protected override IStorageAdapter<byte[]> CreateMissingSource() =>
    new BinaryFileStorageAdapter(_dir.Fresh(".bin"));

  protected override byte[] SampleData => [0, 1, 2, 250, 255];
}

/// <summary>Runs <see cref="IStorageAdapterLaws{T}"/> against <see cref="TextFileStorageAdapter"/>.</summary>
[LawsSubject(typeof(TextFileStorageAdapter))]
[TestFixture]
public class TextFileStorageAdapterLaws : IStorageAdapterLaws<string>
{
  private readonly TempDirectory _dir = new();

  [SetUp]
  public void SetUp() => _dir.Create();

  [TearDown]
  public void TearDown() => _dir.Delete();

  protected override IStorageAdapter<string> CreateWellFormed() =>
    new TextFileStorageAdapter(_dir.Fresh(".txt"));

  protected override IStorageAdapter<string> CreateMissingSource() =>
    new TextFileStorageAdapter(_dir.Fresh(".txt"));

  protected override string SampleData => "Flowthru\nline two ✓";
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against
/// <see cref="DirectoryStorageAdapter{T}"/> over text files.
/// </summary>
[LawsSubject(typeof(DirectoryStorageAdapter<>))]
[TestFixture]
public class DirectoryStorageAdapterLaws : IStorageAdapterLaws<DirectoryOf<string>>
{
  private readonly TempDirectory _dir = new();

  [SetUp]
  public void SetUp() => _dir.Create();

  [TearDown]
  public void TearDown() => _dir.Delete();

  private string _current = null!;

  private DirectoryStorageAdapter<string> Create()
  {
    _current = _dir.Fresh("");
    return new(_current, "*.txt", path => new TextFileStorageAdapter(path));
  }

  protected override IStorageAdapter<DirectoryOf<string>> CreateWellFormed() => Create();

  protected override IStorageAdapter<DirectoryOf<string>> CreateMissingSource() => Create();

  // Keys are full file paths, under the directory the last adapter was built over.
  protected override DirectoryOf<string> SampleData =>
    new(
      new Dictionary<string, string>
      {
        [Path.Combine(_current, "a.txt")] = "alpha",
        [Path.Combine(_current, "b.txt")] = "beta",
      }
    );

  protected override IEqualityComparer<DirectoryOf<string>>? Comparer { get; } =
    new DirectoryComparer();

  private sealed class DirectoryComparer : IEqualityComparer<DirectoryOf<string>>
  {
    public bool Equals(DirectoryOf<string>? x, DirectoryOf<string>? y) =>
      x is not null
      && y is not null
      && x.Count == y.Count
      && x.All(kv => y.TryGetValue(kv.Key, out var v) && v == kv.Value);

    public int GetHashCode(DirectoryOf<string> obj) => obj.Count;
  }
}

/// <summary>Runs <see cref="IStorageAdapterLaws{T}"/> against <see cref="SingletonJsonAdapter{T}"/>.</summary>
[LawsSubject(typeof(SingletonJsonAdapter<>))]
[TestFixture]
public class SingletonJsonAdapterLaws : IStorageAdapterLaws<SingletonRow>
{
  private readonly TempDirectory _dir = new();

  [SetUp]
  public void SetUp() => _dir.Create();

  [TearDown]
  public void TearDown() => _dir.Delete();

  protected override IStorageAdapter<SingletonRow> CreateWellFormed() =>
    new SingletonJsonAdapter<SingletonRow>(_dir.Fresh(".json"));

  protected override IStorageAdapter<SingletonRow> CreateMissingSource() =>
    new SingletonJsonAdapter<SingletonRow>(_dir.Fresh(".json"));

  protected override SingletonRow SampleData { get; } =
    new()
    {
      Id = Guid.Parse("8b0f9a3e-7a43-4c43-9b3e-3c7e7d0b1a01"),
      Name = "alpha",
      Value = 7,
    };
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against the configuration
/// adapter (read-only): the well-formed adapter reads a populated section.
/// </summary>
[LawsSubject(typeof(ConfigurationStorageAdapter<>))]
[TestFixture]
public class ConfigurationStorageAdapterLaws
  : IStorageAdapterLaws<ConfigurationStorageAdapterLaws.Settings>
{
  public sealed class Settings
  {
    public string Name { get; set; } = "";
    public int Retries { get; set; }
  }

  private static IConfiguration Config() =>
    new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["App:Name"] = "flowthru", ["App:Retries"] = "3" }
      )
      .Build();

  protected override IStorageAdapter<Settings> CreateWellFormed() =>
    new ConfigurationStorageAdapter<Settings>(
      new ConfigurationItem<Settings>("Settings", Config().GetSection("App"))
    );

  protected override IStorageAdapter<Settings> CreateMissingSource() =>
    new ConfigurationStorageAdapter<Settings>(
      new ConfigurationItem<Settings>("Settings", Config().GetSection("Missing"))
    );

  protected override Settings SampleData { get; } = new() { Name = "flowthru", Retries = 3 };

  protected override IEqualityComparer<Settings>? Comparer { get; } = new SettingsComparer();

  private sealed class SettingsComparer : IEqualityComparer<Settings>
  {
    public bool Equals(Settings? x, Settings? y) =>
      x is not null && y is not null && x.Name == y.Name && x.Retries == y.Retries;

    public int GetHashCode(Settings obj) => obj.Retries;
  }
}

/// <summary>A temp directory for a laws subclass that already has a base class.</summary>
internal sealed class TempDirectory
{
  public string Root { get; private set; } = null!;

  public void Create()
  {
    Root = Path.Combine(Path.GetTempPath(), $"flowthru-core-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Root);
  }

  public void Delete()
  {
    if (Directory.Exists(Root))
      Directory.Delete(Root, recursive: true);
  }

  /// <summary>A path under <see cref="Root"/> nothing has written yet.</summary>
  public string Fresh(string extension) => Path.Combine(Root, $"{Guid.NewGuid():N}{extension}");
}
