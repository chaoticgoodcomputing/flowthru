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
  /// Say where <paramref name="root"/> is: the directory the local bindings
  /// that name it (<c>b.Csv().OnLocal(root).At("companies.csv")</c>) sit
  /// under, e.g. <c>flowthru.BindRoot(LocalRoot.Data, Path.Combine(basePath, "Data"))</c>.
  /// Configuration can override it under <c>Flowthru:Roots:&lt;Name&gt;</c>.
  /// A root a binding names that nothing binds fails pre-flight (FT3019).
  /// </summary>
  /// <param name="builder">The builder.</param>
  /// <param name="root">The root, as the catalog declares it.</param>
  /// <param name="directory">
  /// Its directory, which must be absolute: a root never depends on the
  /// current directory.
  /// </param>
  /// <exception cref="ArgumentException"><paramref name="directory"/> is blank or relative.</exception>
  /// <exception cref="InvalidOperationException">
  /// <paramref name="root"/> is already bound to another directory. Binding
  /// it again to the same directory does nothing; to move it per
  /// environment, configure <c>Flowthru:Roots:&lt;Name&gt;</c>.
  /// </exception>
  public static IFlowthruBuilder BindRoot(
    this IFlowthruBuilder builder,
    LocalRoot root,
    string directory
  )
  {
    ArgumentNullException.ThrowIfNull(builder);
    ArgumentNullException.ThrowIfNull(root);
    // Validates the directory the same way a hand-built context does.
    BindingContext.Empty.WithRoot(root, directory);
    var bound = builder
      .Services.Select(d => d.ImplementationInstance)
      .OfType<RootBinding>()
      .FirstOrDefault(b => b.Root.Equals(root));
    if (bound is not null)
    {
      if (SameDirectory(bound.Directory, directory))
        return builder;
      throw new InvalidOperationException(
        $"Root '{root.Name}' is already bound to '{bound.Directory}', so it can't also be bound "
          + $"to '{directory}'. Bind each root once; to move it per environment, configure "
          + $"{root.ConfigurationKey}."
      );
    }
    builder.Services.AddSingleton(new RootBinding(root, directory));
    return builder;
  }

  private static bool SameDirectory(string a, string b) =>
    string.Equals(
      Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
      Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
      OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
    );

  /// <summary>
  /// Store Flowthru's cache manifest where a binding description says, e.g.
  /// <c>UseCacheStorage(b =&gt; b.Json().OnLocal(Roots.State).At("cache.json"))</c>.
  /// Use this when the manifest lives in the same place in every environment.
  /// The item is labelled <see cref="CacheStorage.Label"/>, so its binding
  /// values are overridable under
  /// <c>Flowthru:Catalog:flowthru.cache:&lt;Key&gt;</c>. A root it names
  /// resolves like any binding's (<c>BindRoot</c>). The default, if no
  /// overload is called, is <c>.flowthru/cache.json</c> in the process's
  /// working directory. Last call wins.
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
  /// item: under its own label, against the host's roots. Last call wins.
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
  /// <c>UseRecordedMetadataStorage(b =&gt; b.Json().OnLocal(Roots.State).At("metadata.json"))</c>.
  /// Use this when the document lives in the same place in every environment.
  /// Recorded metadata is durable state, such as invalid-item marks, that no
  /// run can regenerate; every catalog that doesn't bind its own
  /// (<c>CatalogAbstract.BindRecordedMetadata</c>) shares this one. The
  /// default is <c>.flowthru/metadata.json</c> in the process's working
  /// directory, which is gitignored: bind it somewhere durable to keep the
  /// state. The item is labelled <c>flowthru.metadata</c>, so its binding
  /// values are overridable under
  /// <c>Flowthru:Catalog:flowthru.metadata:&lt;Key&gt;</c>. A root it names
  /// resolves like any binding's (<c>BindRoot</c>). Last call wins.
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
  /// catalog item: under its own label, against the host's roots. Last call
  /// wins.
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
/// A root bound with <see cref="FlowthruBuilderExtensions.BindRoot"/>.
/// </summary>
internal sealed record RootBinding(LocalRoot Root, string Directory)
{
  /// <summary>
  /// The binding context of a host: its configuration, its bound roots and
  /// its services.
  /// </summary>
  public static BindingContext HostContext(IServiceProvider services) =>
    services
      .GetServices<RootBinding>()
      .Aggregate(
        new BindingContext(
          configuration: services.GetService<IConfiguration>(),
          services: services
        ),
        (context, bound) => context.WithRoot(bound.Root, bound.Directory)
      );
}

/// <summary>The framework-owned cache manifest item.</summary>
internal static class CacheStorage
{
  /// <summary>The cache manifest item's label.</summary>
  public const string Label = "flowthru.cache";

  /// <summary>Where the manifest lives unless the host says otherwise.</summary>
  public const string DefaultPath = ".flowthru/cache.json";

  /// <summary>
  /// The default binding: <see cref="DefaultPath"/> as JSON, in the
  /// process's working directory.
  /// </summary>
  public static IBinding<CacheManifest> DefaultBinding =>
    BindingBuilder<CacheManifest>
      .Instance.Json()
      .OnLocal(LocalRoot.WorkingDirectory)
      .At(DefaultPath);

  /// <summary>
  /// The manifest item over <paramref name="binding"/>, resolved against the
  /// host's configuration, roots and services.
  /// </summary>
  public static IItem<CacheManifest> Bind(
    IServiceProvider services,
    IBinding<CacheManifest> binding
  )
  {
    var context = RootBinding.HostContext(services);
    var resolved = context.Resolve(Label, binding);
    return new Item<CacheManifest>(Label, resolved.CreateAdapter(context.ForItem(Label)))
    {
      BindingListing = BindingListing.Of(
        Label,
        resolved,
        bindsImplicitly: false,
        context
      ),
    };
  }
}
