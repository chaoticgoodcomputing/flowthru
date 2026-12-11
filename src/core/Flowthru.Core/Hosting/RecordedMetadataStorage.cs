using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Hosting;

/// <summary>The framework-owned recorded-metadata items.</summary>
internal static class RecordedMetadataStorage
{
  /// <summary>The host's recorded-metadata item's label.</summary>
  public const string Label = "flowthru.metadata";

  /// <summary>Where the host's recorded metadata lives unless the host says otherwise.</summary>
  public const string DefaultPath = ".flowthru/metadata.json";

  /// <summary>The default binding: <see cref="DefaultPath"/> as JSON.</summary>
  public static IBinding<RecordedMetadata> DefaultBinding =>
    BindingBuilder<RecordedMetadata>.Instance.Json().AtPath(DefaultPath);

  /// <summary>The label of the recorded-metadata item a catalog binds itself.</summary>
  public static string LabelFor(string catalogLabel) => $"{Label}.{catalogLabel}";

  /// <summary>
  /// The recorded-metadata item over <paramref name="binding"/>, labelled
  /// <paramref name="label"/> and resolved against the host's configuration,
  /// services and storage-medium resolver (no data root: the document belongs
  /// to the project, not to its data).
  /// </summary>
  public static IItem<RecordedMetadata> Bind(
    IServiceProvider services,
    IBinding<RecordedMetadata> binding,
    string label = Label
  )
  {
    var context = new BindingContext(
      configuration: services.GetService<IConfiguration>(),
      services: services,
      resolver: services.GetService<IStorageMediumResolver>()
    );
    var resolved = context.Resolve(label, binding);
    return new Item<RecordedMetadata>(label, resolved.CreateAdapter(context.ForItem(label)));
  }
}
