using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.State;
using static SpaceflightsHybridCatalog.Catalogs.Deployment;

namespace SpaceflightsHybridCatalog.Catalogs;

// Flowthru's own state: the cache manifest (which steps' outputs are current)
// and the recorded metadata (marks no run can regenerate). Each environment
// keeps its own, because each writes its own data: Staging's cache must not
// say Production's tables are current. A store that's the same everywhere
// would be `UseCacheStorage(b => …)` in Program.cs; one that differs per
// environment is a catalog item like these, handed to `UseCacheStorage(sp => …)`.
//
// Local paths are under LocalRoot.Data, like any item's, and each path
// is overridable under Flowthru:Catalog:<Label>:Path. The recorded metadata is
// declared .Persistent(), so every environment's store must keep it past the
// run, and that store must hold a state lock (a local file, an S3 object or an
// EF Core document), or pre-flight refuses it (FT3031).

/// <summary>Where each environment keeps Flowthru's cache manifest and recorded metadata.</summary>
public sealed class StateCatalog : CatalogAbstract<Deployment>
{
  #region docs:state-catalog
  /// <summary>Which steps' outputs are current, per environment.</summary>
  public IItem<CacheManifest> Cache =>
    Declare(
      Item.Of<CacheManifest>("State.Cache")
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/cache.json"),
              Staging => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/staging/cache.json"),
              Production => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/production/cache.json"),
            }
        )
    );

  /// <summary>Invalid-item marks and other state no run can regenerate, per environment.</summary>
  public IItem<RecordedMetadata> Metadata =>
    Declare(
      Item.Of<RecordedMetadata>("State.Metadata")
        .Persistent()
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/metadata.json"),
              Staging => b.Json().OnLocal(LocalRoot.Data).At(".flowthru/staging/metadata.json"),
              Production => b.Json()
                .OnLocal(LocalRoot.Data)
                .At(".flowthru/production/metadata.json"),
            }
        )
    );
  #endregion
}
