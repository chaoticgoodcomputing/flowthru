using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using Flowthru.Data.Storage;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// The file-backed fingerprint laws: each subclass builds its adapter over a
/// file holding a few bytes, and the mutation appends one, so the file's
/// fingerprint must change.
/// </summary>
public abstract class FileBackedFingerprintLaws : ISupportsFingerprintLaws
{
  private readonly TempDirectory _dir = new();
  private string? _path;

  [SetUp]
  public void SetUp() => _dir.Create();

  [TearDown]
  public void TearDown() => _dir.Delete();

  /// <summary>The file's extension.</summary>
  protected abstract string Extension { get; }

  /// <summary>Build the adapter under test over <paramref name="path"/>.</summary>
  protected abstract ISupportsFingerprint Over(string path);

  protected override ISupportsFingerprint CreateProbe()
  {
    _path = _dir.Fresh(Extension);
    File.WriteAllText(_path, "[]");
    return Over(_path);
  }

  protected override Task Mutate(ISupportsFingerprint probe)
  {
    File.AppendAllText(
      _path ?? throw new InvalidOperationException("CreateProbe was not called."),
      " "
    );
    return Task.CompletedTask;
  }
}

/// <summary>Runs <see cref="ISupportsFingerprintLaws"/> against <see cref="BinaryFileStorageAdapter"/>.</summary>
[LawsSubject(typeof(BinaryFileStorageAdapter))]
[TestFixture]
public class BinaryFileStorageAdapterFingerprintLaws : FileBackedFingerprintLaws
{
  protected override string Extension => ".bin";

  protected override ISupportsFingerprint Over(string path) => new BinaryFileStorageAdapter(path);
}

/// <summary>Runs <see cref="ISupportsFingerprintLaws"/> against <see cref="TextFileStorageAdapter"/>.</summary>
[LawsSubject(typeof(TextFileStorageAdapter))]
[TestFixture]
public class TextFileStorageAdapterFingerprintLaws : FileBackedFingerprintLaws
{
  protected override string Extension => ".txt";

  protected override ISupportsFingerprint Over(string path) => new TextFileStorageAdapter(path);
}

/// <summary>
/// Runs <see cref="ISupportsFingerprintLaws"/> against
/// <see cref="ComposedStorageAdapter{TContainer, TRow}"/>, which fingerprints
/// through its medium.
/// </summary>
[LawsSubject(typeof(ComposedStorageAdapter<,>))]
[TestFixture]
public class ComposedStorageAdapterFingerprintLaws : FileBackedFingerprintLaws
{
  protected override string Extension => ".json";

  protected override ISupportsFingerprint Over(string path) =>
    new ComposedStorageAdapter<IEnumerable<TestRow>, TestRow>(
      new FileStorageMedium(path),
      new JsonFormatSerializer<TestRow>(),
      new EnumerableContainerAdapter<TestRow>()
    );
}

/// <summary>
/// Runs <see cref="ISupportsFingerprintLaws"/> against
/// <see cref="SingletonJsonAdapter{T}"/>, which fingerprints through its medium.
/// </summary>
[LawsSubject(typeof(SingletonJsonAdapter<>))]
[TestFixture]
public class SingletonJsonAdapterFingerprintLaws : FileBackedFingerprintLaws
{
  protected override string Extension => ".json";

  protected override ISupportsFingerprint Over(string path) =>
    new SingletonJsonAdapter<SingletonRow>(path);
}

/// <summary>
/// The configuration fingerprint laws: the probe reads a section of an
/// in-memory configuration, and the mutation changes one of its values.
/// </summary>
public abstract class ConfigurationFingerprintLaws : ISupportsFingerprintLaws
{
  private IConfigurationRoot? _config;

  /// <summary>Build the probe under test over <paramref name="item"/>.</summary>
  private protected abstract ISupportsFingerprint Over(
    ConfigurationItem<ConfigurationStorageAdapterLaws.Settings> item
  );

  protected override ISupportsFingerprint CreateProbe()
  {
    _config = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["App:Name"] = "flowthru", ["App:Retries"] = "3" }
      )
      .Build();
    return Over(
      new ConfigurationItem<ConfigurationStorageAdapterLaws.Settings>(
        "Settings",
        _config.GetSection("App")
      )
    );
  }

  protected override Task Mutate(ISupportsFingerprint probe)
  {
    (_config ?? throw new InvalidOperationException("CreateProbe was not called."))["App:Retries"] =
      "4";
    return Task.CompletedTask;
  }
}

/// <summary>Runs <see cref="ISupportsFingerprintLaws"/> against a configuration item.</summary>
[LawsSubject(typeof(ConfigurationItem<>))]
[TestFixture]
public class ConfigurationItemFingerprintLaws : ConfigurationFingerprintLaws
{
  private protected override ISupportsFingerprint Over(
    ConfigurationItem<ConfigurationStorageAdapterLaws.Settings> item
  ) => item;
}

/// <summary>Runs <see cref="ISupportsFingerprintLaws"/> against the configuration storage adapter.</summary>
[LawsSubject(typeof(ConfigurationStorageAdapter<>))]
[TestFixture]
public class ConfigurationStorageAdapterFingerprintLaws : ConfigurationFingerprintLaws
{
  private protected override ISupportsFingerprint Over(
    ConfigurationItem<ConfigurationStorageAdapterLaws.Settings> item
  ) => new ConfigurationStorageAdapter<ConfigurationStorageAdapterLaws.Settings>(item);
}

/// <summary>
/// Runs <see cref="ISupportsStagedLeftoverCleanupLaws"/> against
/// <see cref="ComposedStorageAdapter{TContainer, TRow}"/>, which sweeps its
/// file medium's staging: leftovers are staged writes abandoned through the
/// adapter, as a crash between staging and promoting would leave them.
/// </summary>
[LawsSubject(typeof(ComposedStorageAdapter<,>))]
[TestFixture]
public class ComposedStorageAdapterLeftoverCleanupLaws : ISupportsStagedLeftoverCleanupLaws
{
  private const string Target = "rows.json";

  private static ComposedStorageAdapter<IEnumerable<TestRow>, TestRow> Adapter(string directory) =>
    new(
      new FileStorageMedium(Path.Combine(directory, Target)),
      new JsonFormatSerializer<TestRow>(),
      new EnumerableContainerAdapter<TestRow>()
    );

  protected override ISupportsStagedLeftoverCleanup CreateCleanup(string directory) =>
    Adapter(directory);

  protected override async Task<IReadOnlyList<string>> PlantLeftovers(string directory)
  {
    Directory.CreateDirectory(directory);
    var before = Directory.GetFileSystemEntries(directory).ToHashSet();
    for (var i = 0; i < 2; i++)
    {
      var staged = await Adapter(directory)
        .Stage([new TestRow { Id = i, Name = "abandoned" }])
        .Run();
      Assert.That(
        staged,
        Is.InstanceOf<Flowthru.Prelude.EffResult<IStagedWrite<IEnumerable<TestRow>>>.Success>()
      );
    }
    return Directory.GetFileSystemEntries(directory).Where(e => !before.Contains(e)).ToList();
  }

  protected override IReadOnlyList<string> PlantUserFiles(string directory) =>
    [
      WriteFile(Path.Combine(directory, Target)),
      WriteFile(Path.Combine(directory, "notes.txt")),
      WriteFile(Path.Combine(directory, ".other.json.flowthru-staged-0123")),
    ];
}

/// <summary>
/// Runs <see cref="ISupportsStagedLeftoverCleanupLaws"/> against
/// <see cref="SingletonJsonAdapter{T}"/>, which sweeps its file medium's
/// staging: leftovers are staged writes abandoned through the adapter.
/// </summary>
[LawsSubject(typeof(SingletonJsonAdapter<>))]
[TestFixture]
public class SingletonJsonAdapterLeftoverCleanupLaws : ISupportsStagedLeftoverCleanupLaws
{
  private const string Target = "doc.json";

  private static SingletonJsonAdapter<SingletonRow> Adapter(string directory) =>
    new(Path.Combine(directory, Target));

  protected override ISupportsStagedLeftoverCleanup CreateCleanup(string directory) =>
    Adapter(directory);

  protected override async Task<IReadOnlyList<string>> PlantLeftovers(string directory)
  {
    Directory.CreateDirectory(directory);
    var before = Directory.GetFileSystemEntries(directory).ToHashSet();
    for (var i = 0; i < 2; i++)
    {
      var staged = await Adapter(directory)
        .Stage(
          new SingletonRow
          {
            Id = Guid.NewGuid(),
            Name = "abandoned",
            Value = i,
          }
        )
        .Run();
      Assert.That(
        staged,
        Is.InstanceOf<Flowthru.Prelude.EffResult<IStagedWrite<SingletonRow>>.Success>()
      );
    }
    return Directory.GetFileSystemEntries(directory).Where(e => !before.Contains(e)).ToList();
  }

  protected override IReadOnlyList<string> PlantUserFiles(string directory) =>
    [
      WriteFile(Path.Combine(directory, Target)),
      WriteFile(Path.Combine(directory, "other.json")),
      WriteFile(Path.Combine(directory, ".other.json.flowthru-staged-0123")),
      WriteFile(Path.Combine(directory, "sub", $".{Target}.flowthru-staged-0123")),
    ];
}
