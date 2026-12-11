using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Core.Tests.Laws;

/// <summary>
/// Runs <see cref="IHasServiceDependenciesLaws{T}"/> against a composed
/// adapter over a local file, which uses no shared service.
/// </summary>
[TestFixture]
public class ComposedStorageAdapterServiceDependencyLaws
  : IHasServiceDependenciesLaws<IEnumerable<TestRow>>
{
  protected override IStorageAdapter<IEnumerable<TestRow>> CreateAdapter() =>
    new ComposedStorageAdapter<IEnumerable<TestRow>, TestRow>(
      new FileStorageMedium(Path.Combine(Path.GetTempPath(), $"laws-{Guid.NewGuid():N}.json")),
      new JsonFormatSerializer<TestRow>(),
      new EnumerableContainerAdapter<TestRow>()
    );
}

/// <summary>Runs <see cref="IHasStorageKindLaws{T}"/> against the configuration binding's adapter.</summary>
[TestFixture]
public class ConfigurationStorageAdapterStorageKindLaws : IHasStorageKindLaws<LawSettings>
{
  protected override IStorageAdapter<LawSettings> CreateAdapter() =>
    new ConfigurationStorageAdapter<LawSettings>(
      LawFixtures.ConfigurationItem(LawFixtures.Configuration())
    );
}

/// <summary>Runs <see cref="ISupportsStateLockLaws"/> against <see cref="FileStorageMedium"/>.</summary>
public class FileStorageMediumStateLockLaws : ISupportsStateLockLaws
{
  private readonly List<string> _directories = [];

  protected override Func<ISupportsStateLock> NewStore()
  {
    var directory = Directory
      .CreateDirectory(Path.Combine(Path.GetTempPath(), $"lock-laws-{Guid.NewGuid():N}"))
      .FullName;
    _directories.Add(directory);
    var path = Path.Combine(directory, "state", "metadata.json");
    return () => new FileStorageMedium(path);
  }

  [TearDown]
  public void RemoveDirectories()
  {
    foreach (var directory in _directories)
      if (Directory.Exists(directory))
        Directory.Delete(directory, recursive: true);
    _directories.Clear();
  }
}

/// <summary>Runs <see cref="ISupportsStateLockLaws"/> against <see cref="MemoryStorageAdapter{T}"/>.</summary>
public class MemoryStorageAdapterStateLockLaws : ISupportsStateLockLaws
{
  protected override Func<ISupportsStateLock> NewStore()
  {
    var adapter = new MemoryStorageAdapter<int>();
    return () => adapter;
  }

  protected override FlowIO<bool>? DocumentExists(ISupportsStateLock subject) =>
    ((MemoryStorageAdapter<int>)subject).Exists();
}
