using Flowthru.Data.Catalog.Configuration;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Binds an options record to a section of the host's configuration.
/// </summary>
public static class ConfigurationBindingExtensions
{
  /// <summary>
  /// Bind the item to a section of the host's <see cref="IConfiguration"/>
  /// (the one registered with <c>UseConfiguration(…)</c>). Name the section
  /// with <see cref="ConfigurationBindingBuilder{T}.AtSection"/>.
  /// </summary>
  /// <example>
  /// <code>
  /// public IItem&lt;SplitOptions&gt; SplitOptions =&gt;
  ///   Declare(Item.Of&lt;SplitOptions&gt;("SplitOptions")
  ///     .Bind(b =&gt; b.FromConfiguration().AtSection("Flowthru:Flows:SplitOptions")));
  /// </code>
  /// </example>
  /// <typeparam name="T">
  /// The options record: a reference type with a parameterless constructor
  /// and settable properties, as <see cref="ConfigurationBinder"/> requires.
  /// </typeparam>
  public static ConfigurationBindingBuilder<T> FromConfiguration<T>(this BindingBuilder<T> builder)
    where T : class, new()
  {
    ArgumentNullException.ThrowIfNull(builder);
    return ConfigurationBindingBuilder<T>.Instance;
  }
}

/// <summary>
/// The first half of <c>b.FromConfiguration().AtSection(…)</c>: a
/// configuration binding isn't complete until it names its section.
/// </summary>
/// <typeparam name="T">The options record.</typeparam>
public sealed class ConfigurationBindingBuilder<T>
  where T : class, new()
{
  internal static ConfigurationBindingBuilder<T> Instance { get; } = new();

  private ConfigurationBindingBuilder() { }

  /// <summary>
  /// The colon-separated section path, e.g.
  /// <c>"Flowthru:Flows:DataScience:ModelOptions"</c>.
  /// </summary>
  public ConfigurationBinding<T> AtSection(string sectionPath)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(sectionPath);
    return new ConfigurationBinding<T>(sectionPath);
  }
}

/// <summary>
/// A read-only binding to a section of the host's configuration. The item's
/// fingerprint hashes the section's values, so changing a value invalidates
/// the cached outputs downstream of it.
/// </summary>
/// <typeparam name="T">The options record.</typeparam>
public sealed record ConfigurationBinding<T> : IBinding<T>
  where T : class, new()
{
  /// <summary>The configuration key of the section path.</summary>
  public const string SectionKey = "Section";

  internal ConfigurationBinding(string section)
  {
    Section = section;
  }

  /// <summary>The colon-separated section path.</summary>
  public string Section { get; private init; }

  /// <inheritdoc/>
  public string Format => "configuration";

  /// <inheritdoc/>
  public IReadOnlyDictionary<string, string> Values =>
    new Dictionary<string, string> { [SectionKey] = Section };

  /// <inheritdoc/>
  public IReadOnlyList<string> AcceptedKeys => [SectionKey];

  private const string ReadOnlyBecause =
    "it is bound to a section of the host's configuration, which a flow can read but not write";

  /// <inheritdoc/>
  /// <remarks>
  /// Read-only (<see cref="BindingTraits.ReadOnlyReason"/>): a step that
  /// writes the item fails hermetic pre-flight.
  /// </remarks>
  public BindingTraits Traits { get; } = new() { ReadOnlyReason = ReadOnlyBecause };

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  /// <inheritdoc/>
  public IReadOnlyList<Quality.ResourceCheck> ResourceChecks => [];

  /// <inheritdoc/>
  public Quality.StructuralChecks<T> StructuralChecks => Quality.StructuralChecks<T>.Standard;

  /// <inheritdoc/>
  public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    return values.TryGetValue(SectionKey, out var section) ? this with { Section = section } : this;
  }

  /// <inheritdoc/>
  public IStorageAdapter<T> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    var label = context.ItemLabel ?? typeof(T).Name;
    var configuration =
      context.Configuration
      ?? throw new InvalidOperationException(
        $"Item '{label}' is bound to configuration section '{Section}', but the host has no "
          + "IConfiguration. Register one with UseConfiguration(…)."
      );
    return new ConfigurationStorageAdapter<T>(
      new ConfigurationItem<T>(label, configuration.GetSection(Section))
    );
  }
}

/// <summary>
/// Storage adapter over a <see cref="ConfigurationItem{T}"/>: reads the
/// section, refuses writes, and fingerprints the section's values. Its
/// storage kind, <see cref="Kind"/>, marks the item as configuration, whose
/// checks run at <c>Hermetic</c>.
/// </summary>
internal sealed class ConfigurationStorageAdapter<T>
  : IStorageAdapter<T>,
    ISupportsFingerprint,
    IHasStorageKind
  where T : class, new()
{
  /// <summary>The storage kind of a configuration-bound item.</summary>
  public const string Kind = "configuration";

  private readonly ConfigurationItem<T> _item;

  public ConfigurationStorageAdapter(ConfigurationItem<T> item)
  {
    _item = item;
  }

  public StorageTraits Traits { get; } = new() { CanWrite = false };

  public string StorageKind => Kind;

  public FlowIO<T> Load() => _item.Load();

  public FlowIO<FlowUnit> Save(T data) => _item.Save(data);

  public FlowIO<bool> Exists() => _item.Exists();

  public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _item.ProbeSample();

  public FlowIO<ValidationResult> ProbeAllRows() => _item.ProbeSample();

  public FlowIO<ValidationResult> ProbeWriteTarget() => _item.ProbeWriteTarget();

  public FlowIO<string> Fingerprint() => _item.TryGetFingerprint()!;
}
