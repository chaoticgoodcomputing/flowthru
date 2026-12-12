using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flowthru.Hosting;

/// <summary>
/// Convenience extensions over <see cref="IFlowthruBuilder"/>. Each
/// composes with the interface's primitive methods — they're discoverable
/// affordances rather than new contracts.
/// </summary>
public static class FlowthruBuilderExtensions
{
  /// <summary>
  /// Set the directory that relative paths in item bindings
  /// (<c>.Bind(b =&gt; b.Csv().AtPath("_01_Raw/companies.csv"))</c>) resolve
  /// against. Absolute paths and URIs are used as written. Last call wins.
  /// </summary>
  /// <param name="builder">The builder.</param>
  /// <param name="path">The data root directory.</param>
  public static IFlowthruBuilder UseDataRoot(this IFlowthruBuilder builder, string path)
  {
    ArgumentNullException.ThrowIfNull(builder);
    if (string.IsNullOrWhiteSpace(path))
      throw new ArgumentException("Data root cannot be null or whitespace.", nameof(path));
    builder.Services.Replace(ServiceDescriptor.Singleton(new DataRoot(path)));
    return builder;
  }

  /// <summary>
  /// Store Flowthru's cache manifest where a binding description says, e.g.
  /// <c>UseCacheStorage(b =&gt; b.Json().AtPath(".flowthru/cache.json"))</c>.
  /// Use this when the manifest lives in the same place in every environment.
  /// The item is labelled <see cref="CacheStorage.Label"/>, so its binding
  /// values are overridable under
  /// <c>Flowthru:Catalog:flowthru.cache:&lt;Key&gt;</c>. A relative path is
  /// not resolved against the data root: the manifest belongs to the
  /// project, not to its data. The default, if no overload is called, is
  /// <c>.flowthru/cache.json</c>. Last call wins.
  /// </summary>
  /// <remarks>
  /// Unlike recorded metadata, the manifest may be held in memory
  /// (<c>b.Memory()</c>): a run can rebuild it, so memory only means nothing
  /// is cached from one run to the next.
  /// </remarks>
  /// <param name="builder">The builder.</param>
  /// <param name="bind">Returns the manifest's binding description.</param>
  public static IFlowthruBuilder UseCacheStorage(
    this IFlowthruBuilder builder,
    Func<BindingBuilder<CacheManifest>, IBinding<CacheManifest>> bind
  )
  {
    ArgumentNullException.ThrowIfNull(builder);
    ArgumentNullException.ThrowIfNull(bind);
    var binding =
      bind(BindingBuilder<CacheManifest>.Instance)
      ?? throw new InvalidOperationException(
        "The UseCacheStorage delegate returned null; return a binding description."
      );
    return builder.UseCacheStorage(sp => CacheStorage.Bind(sp, binding));
  }

  /// <summary>
  /// Store Flowthru's cache manifest in a catalog item, e.g.
  /// <c>UseCacheStorage(sp =&gt; sp.GetRequiredService&lt;StateCatalog&gt;().Cache)</c>.
  /// Use this when the manifest's place differs per environment: declare it
  /// in a catalog with <c>.Bind((env, b) =&gt; env switch { … })</c>, register
  /// the catalog, and hand its item here. The item binds like any catalog
  /// item: under its own label, and a relative path resolves against the
  /// data root. Last call wins.
  /// </summary>
  /// <param name="builder">The builder.</param>
  /// <param name="item">Returns the cache manifest item; runs once, when the host first needs it.</param>
  public static IFlowthruBuilder UseCacheStorage(
    this IFlowthruBuilder builder,
    Func<IServiceProvider, IItem<CacheManifest>> item
  )
  {
    ArgumentNullException.ThrowIfNull(builder);
    ArgumentNullException.ThrowIfNull(item);
    builder.Services.Replace(ServiceDescriptor.Singleton(item));
    return builder;
  }

  /// <summary>
  /// Store the host's recorded metadata where a binding description says, e.g.
  /// <c>UseRecordedMetadataStorage(b =&gt; b.Json().AtPath("state/metadata.json"))</c>.
  /// Use this when the document lives in the same place in every environment.
  /// Recorded metadata is durable state, such as invalid-item marks, that no
  /// run can regenerate; every catalog that doesn't bind its own
  /// (<c>CatalogAbstract.BindRecordedMetadata</c>) shares this one. The
  /// default is <c>.flowthru/metadata.json</c>, which is gitignored: bind it
  /// somewhere durable to keep the state. The item is labelled
  /// <c>flowthru.metadata</c>, so its binding values are overridable under
  /// <c>Flowthru:Catalog:flowthru.metadata:&lt;Key&gt;</c>. A relative path is
  /// not resolved against the data root. Last call wins.
  /// </summary>
  /// <remarks>
  /// The binding's medium half must persist (<see cref="IPersistentMedium"/>),
  /// so <c>b.Memory()</c> doesn't compile here: state held in memory would be
  /// lost with the process, and with it every invalid mark and ownership
  /// record. Its store must also hold a state lock (a local file, an S3
  /// object, an EF Core document); pre-flight refuses one that can't (FT3031).
  /// </remarks>
  /// <param name="builder">The builder.</param>
  /// <param name="bind">Returns the document's binding description.</param>
  public static IFlowthruBuilder UseRecordedMetadataStorage(
    this IFlowthruBuilder builder,
    Func<
      BindingBuilder<RecordedMetadata>,
      IBinding<RecordedMetadata, object, IPersistentMedium>
    > bind
  )
  {
    ArgumentNullException.ThrowIfNull(builder);
    ArgumentNullException.ThrowIfNull(bind);
    var binding =
      bind(BindingBuilder<RecordedMetadata>.Instance)
      ?? throw new InvalidOperationException(
        "The UseRecordedMetadataStorage delegate returned null; return a binding description."
      );
    return builder.UseRecordedMetadataStorage(sp => RecordedMetadataStorage.Bind(sp, binding));
  }

  /// <summary>
  /// Store the host's recorded metadata in a catalog item, e.g.
  /// <c>UseRecordedMetadataStorage(sp =&gt; sp.GetRequiredService&lt;StateCatalog&gt;().Metadata)</c>.
  /// Use this when the document's place differs per environment: declare it
  /// in a catalog with <c>.Persistent().Bind((env, b) =&gt; env switch { … })</c>,
  /// register the catalog, and hand its item here. The item binds like any
  /// catalog item: under its own label, and a relative path resolves against
  /// the data root. Last call wins.
  /// </summary>
  /// <remarks>
  /// The item must be declared <c>.Persistent()</c>, so the compiler checks
  /// that every arm's medium half persists. The analyzer reports an item it
  /// can see that isn't (FT1419); pre-flight refuses any other (FT3033).
  /// Every arm's store must also hold a state lock (a local file, an S3
  /// object, an EF Core document); pre-flight refuses one that can't (FT3031).
  /// </remarks>
  /// <param name="builder">The builder.</param>
  /// <param name="item">Returns the recorded-metadata item; runs once, when the host first needs it.</param>
  public static IFlowthruBuilder UseRecordedMetadataStorage(
    this IFlowthruBuilder builder,
    Func<IServiceProvider, IItem<RecordedMetadata>> item
  )
  {
    ArgumentNullException.ThrowIfNull(builder);
    ArgumentNullException.ThrowIfNull(item);
    builder.Services.Replace(ServiceDescriptor.Singleton(item));
    return builder;
  }

  /// <summary>
  /// Register an upgrader <c>flowthru migrate</c> runs on a versioned document
  /// an extension persists (<see cref="IVersionedDocument"/>).
  /// </summary>
  /// <param name="builder">The builder.</param>
  /// <param name="upgrader">Upgrades the document by one version.</param>
  public static IFlowthruBuilder RegisterDocumentUpgrader(
    this IFlowthruBuilder builder,
    IDocumentUpgrader upgrader
  )
  {
    ArgumentNullException.ThrowIfNull(builder);
    ArgumentNullException.ThrowIfNull(upgrader);
    builder.Services.AddSingleton(upgrader);
    return builder;
  }

  /// <summary>
  /// Offer a versioned document an extension persists to <c>flowthru migrate</c>,
  /// which upgrades it with the registered <see cref="IDocumentUpgrader"/>s.
  /// </summary>
  /// <param name="builder">The builder.</param>
  /// <param name="factory">Returns the document.</param>
  public static IFlowthruBuilder RegisterVersionedDocument(
    this IFlowthruBuilder builder,
    Func<IServiceProvider, IVersionedDocument> factory
  )
  {
    ArgumentNullException.ThrowIfNull(builder);
    ArgumentNullException.ThrowIfNull(factory);
    builder.Services.AddSingleton(factory);
    return builder;
  }

  /// <summary>
  /// Apply several catalog (and adjacent) registrations as a single
  /// fluent call. Each <paramref name="registrations"/> entry receives
  /// the current builder; the intended idiom is to call
  /// <see cref="IFlowthruBuilder.RegisterCatalog{TCatalog}"/> inside.
  /// </summary>
  /// <remarks>
  /// <para>
  /// This is a grouping affordance over repeated
  /// <c>RegisterCatalog</c> calls. Two patterns it supports cleanly:
  /// </para>
  /// <code>
  /// // Inline grouping at the call site
  /// flowthru.RegisterCatalogs(
  ///   b =&gt; b.RegisterCatalog(_ =&gt; new Catalog(...)),
  ///   b =&gt; b.RegisterCatalog(sp =&gt; new FlowConfig(sp.GetRequiredService&lt;IConfiguration&gt;())));
  ///
  /// // Reusable "catalog bundle" exported by an extension or module
  /// public static class MyCatalogBundle
  /// {
  ///   public static Action&lt;IFlowthruBuilder&gt;[] All =&gt; new Action&lt;IFlowthruBuilder&gt;[]
  ///   {
  ///     b =&gt; b.RegisterCatalog(_ =&gt; new RawCatalog()),
  ///     b =&gt; b.RegisterCatalog(_ =&gt; new IntermediateCatalog()),
  ///     b =&gt; b.RegisterCatalog(_ =&gt; new FeatureCatalog()),
  ///   };
  /// }
  /// flowthru.RegisterCatalogs(MyCatalogBundle.All);
  /// </code>
  /// <para>
  /// The method is not catalog-specific in its dispatch — any
  /// <c>IFlowthruBuilder</c>-using action composes — but the naming
  /// reflects the primary use case (bulk catalog setup) and matches
  /// how extension authors describe the affordance to consumers.
  /// </para>
  /// </remarks>
  /// <param name="builder">The builder.</param>
  /// <param name="registrations">
  /// Zero or more registration actions, each invoked in order with the
  /// builder. Null entries throw <see cref="ArgumentNullException"/>.
  /// </param>
  public static IFlowthruBuilder RegisterCatalogs(
    this IFlowthruBuilder builder,
    params Action<IFlowthruBuilder>[] registrations
  )
  {
    if (builder is null)
      throw new ArgumentNullException(nameof(builder));
    if (registrations is null)
      throw new ArgumentNullException(nameof(registrations));
    for (var i = 0; i < registrations.Length; i++)
    {
      var register = registrations[i];
      if (register is null)
      {
        throw new ArgumentNullException(
          nameof(registrations),
          $"registrations[{i}] is null — every entry must be a non-null Action<IFlowthruBuilder>."
        );
      }
      register(builder);
    }
    return builder;
  }
}

/// <summary>
/// The data root registered with
/// <see cref="FlowthruBuilderExtensions.UseDataRoot"/>.
/// </summary>
internal sealed record DataRoot(string Path);

/// <summary>The framework-owned cache manifest item.</summary>
internal static class CacheStorage
{
  /// <summary>The cache manifest item's label.</summary>
  public const string Label = "flowthru.cache";

  /// <summary>Where the manifest lives unless the host says otherwise.</summary>
  public const string DefaultPath = ".flowthru/cache.json";

  /// <summary>The default binding: <see cref="DefaultPath"/> as JSON.</summary>
  public static IBinding<CacheManifest> DefaultBinding =>
    BindingBuilder<CacheManifest>.Instance.Json().AtPath(DefaultPath);

  /// <summary>
  /// The manifest item over <paramref name="binding"/>, resolved against the
  /// host's configuration and services (no data root).
  /// </summary>
  public static IItem<CacheManifest> Bind(
    IServiceProvider services,
    IBinding<CacheManifest> binding
  )
  {
    var context = new BindingContext(
      configuration: services.GetService<IConfiguration>(),
      services: services
    );
    var resolved = context.Resolve(Label, binding);
    return new Item<CacheManifest>(Label, resolved.CreateAdapter(context.ForItem(Label)))
    {
      BindingListing = BindingListing.Of(
        Label,
        resolved,
        bindsImplicitly: false,
        context.ConfiguredKeys(Label)
      ),
    };
  }
}
