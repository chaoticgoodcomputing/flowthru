using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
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
