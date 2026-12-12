using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Base record for a <b>file format</b>: the half of a file binding that says
/// how values become bytes, with its options and no location. A medium
/// supplies the location: <c>b.Json().OnLocal(Roots.Data).At("orders.json")</c>
/// for a local file, or a medium package's own method for a remote one.
/// </summary>
/// <remarks>
/// <para>
/// Format options come before the medium (<c>b.Csv().WithDelimiter(';').OnLocal(…).At(…)</c>).
/// A format alone is not a binding, so <c>.Bind(b =&gt; b.Json())</c> doesn't
/// compile.
/// </para>
/// <para>
/// A format declares what it can do by implementing capability interfaces
/// (<see cref="IStreamableBinding{TRow}"/>, <see cref="IStreamingSinkBinding{TRow}"/>,
/// <see cref="IStagedWriteBinding{T}"/>). Their obligations read the live
/// medium from <see cref="BindingContext.Medium"/> through <see cref="MediumOf"/>.
/// A derived format reports its options from <see cref="OptionValues"/> and
/// reads them back in <see cref="WithOptionValues"/>.
/// </para>
/// </remarks>
/// <typeparam name="T">The value one file holds.</typeparam>
/// <typeparam name="TSelf">The deriving record.</typeparam>
public abstract record FileFormat<T, TSelf> : IAnd<TSelf, TSelf>, IDeclaresByteEncoding
  where T : notnull
  where TSelf : FileFormat<T, TSelf>
{
  /// <summary>This format as its own type (<c>=&gt; this</c>).</summary>
  protected abstract TSelf Self { get; }

  /// <summary>Canonical lowercase name of the format (<c>"json"</c>).</summary>
  public abstract string Format { get; }

  /// <summary>
  /// How this format encodes a file's bytes, for an engine that reads or
  /// writes them in place (<c>item.InPlace().ByteEncoding</c>): a well-known
  /// encoding (<see cref="ByteEncoding.Parquet"/>, <see cref="ByteEncoding.Csv"/>,
  /// <see cref="ByteEncoding.Json"/>) when engines can read it natively, or
  /// <see cref="ByteEncoding.Opaque"/> when only this format can.
  /// </summary>
  public abstract ByteEncoding ByteEncoding { get; }

  /// <summary>
  /// The file pattern a directory of this format matches by default
  /// (<c>"*.json"</c>).
  /// </summary>
  public abstract string DefaultFilePattern { get; }

  /// <summary>
  /// <c>true</c> when the format's round trip can change values, so <c>Auto</c>
  /// checks also run <c>AfterWrite</c>. Default <c>false</c>.
  /// </summary>
  protected virtual bool LossyRoundTrip => false;

  /// <summary>The traits that decide when the item's checks run.</summary>
  public BindingTraits Traits => new() { LossyRoundTrip = LossyRoundTrip };

  /// <summary>
  /// Build the live adapter that reads and writes this format through
  /// <paramref name="medium"/>.
  /// </summary>
  public abstract IStorageAdapter<T> CreateAdapter(IStorageMedium medium, BindingContext context);

  /// <summary>
  /// Store the value in a local file under <paramref name="root"/>; name the
  /// file, relative to the root's directory, with
  /// <see cref="LocalLocation{T, TFormat}.At"/>:
  /// <c>b.Csv().OnLocal(Roots.Data).At("_01_Raw/companies.csv")</c>. The host
  /// binds the root (<c>flowthru.BindRoot(Roots.Data, directory)</c>);
  /// a root nothing binds fails pre-flight.
  /// </summary>
  public LocalLocation<T, TSelf> OnLocal(LocalRoot root)
  {
    ArgumentNullException.ThrowIfNull(root);
    return new(this, root);
  }

  /// <summary>
  /// Store the value in the local file at <paramref name="path"/>, which must
  /// be absolute: the escape hatch for a one-off file outside every root. A
  /// relative path literal is a build error (FT1421) and any other relative
  /// path a pre-flight error; name its root with
  /// <c>.OnLocal(root).At(path)</c>. A path with a URI scheme
  /// (<c>s3://</c>) is a pre-flight error: bind a remote location through its
  /// medium's method (<c>.OnS3(bucket).At(key)</c>, <c>.OnHttp(baseUri).At(path)</c>).
  /// </summary>
  public FileBinding<T, TSelf, LocalMedium> AtPath(string path) => On(new LocalMedium(path));

  /// <summary>
  /// Join this format with <paramref name="medium"/>: the location's medium
  /// package calls it from its own entry method (<c>.OnS3(bucket).At(key)</c>).
  /// </summary>
  public FileBinding<T, TSelf, TMedium> On<TMedium>(TMedium medium)
    where TMedium : Medium<TMedium> => new(Self, medium);

  /// <summary>
  /// Name the DI service a medium reads and writes through, for a medium
  /// package's entry member to follow:
  /// <c>b.Json().Using&lt;MyDb&gt;().EFCoreDocument("metadata")</c>. The
  /// service is resolved when the item binds, not here.
  /// </summary>
  /// <remarks>
  /// The service is named here rather than on the medium's member because a
  /// C# extension member called with explicit type arguments must be given
  /// every one, the value's type and the format's included.
  /// </remarks>
  public ServiceMedium<T, TSelf, TService> Using<TService>()
    where TService : class => new(Self);

  /// <summary>
  /// Every option key <see cref="WithOptionValues"/> reads, set or not
  /// (<c>NullValues</c>, <c>Sheet</c>); empty for a format with no options.
  /// A list option is named once, by its bare key. A file binding accepts
  /// these and its medium's (<see cref="IBinding{T}.AcceptedKeys"/>);
  /// pre-flight fails any other configured key.
  /// </summary>
  public abstract IReadOnlyList<string> AcceptedKeys { get; }

  /// <summary>
  /// The format's configurable options, keyed by configuration key. Only set
  /// options need appear.
  /// </summary>
  protected virtual IEnumerable<KeyValuePair<string, string>> OptionValues() => [];

  /// <summary>
  /// A copy with the options found in <paramref name="values"/> applied.
  /// Keys outside <see cref="AcceptedKeys"/> are ignored; a malformed value
  /// throws, naming its key.
  /// </summary>
  protected virtual TSelf WithOptionValues(IReadOnlyDictionary<string, string> values) => Self;

  internal IEnumerable<KeyValuePair<string, string>> Options => OptionValues();

  internal TSelf WithOptions(IReadOnlyDictionary<string, string> values) =>
    WithOptionValues(values);

  /// <summary>
  /// The live medium the file binding built for this format, from
  /// <paramref name="context"/>. Capability obligations call it.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// <paramref name="context"/> carries no medium: the obligation was called
  /// other than through a file binding.
  /// </exception>
  protected IStorageMedium MediumOf(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    return context.Medium
      ?? throw new InvalidOperationException(
        $"The {Format} format needs a medium, but the binding context carries none. "
          + "Formats are used through a file binding (b.Json().OnLocal(root).At(…))."
      );
  }

  TSelf IAnd<TSelf, TSelf>.Left => Self;

  TSelf IAnd<TSelf, TSelf>.Right => Self;
}

/// <summary>
/// A file format and a <see cref="LocalRoot"/>, waiting for the file's path
/// under the root: <c>.OnLocal(Roots.Data).At("_01_Raw/companies.csv")</c>.
/// </summary>
/// <typeparam name="T">The value the file holds.</typeparam>
/// <typeparam name="TFormat">The file format.</typeparam>
public sealed class LocalLocation<T, TFormat>
  where T : notnull
  where TFormat : FileFormat<T, TFormat>
{
  private readonly FileFormat<T, TFormat> _format;
  private readonly LocalRoot _root;

  internal LocalLocation(FileFormat<T, TFormat> format, LocalRoot root)
  {
    _format = format;
    _root = root;
  }

  /// <summary>
  /// Store the value in the file at <paramref name="path"/>, relative to the
  /// root's directory.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="path"/> is blank or absolute.</exception>
  public FileBinding<T, TFormat, LocalMedium> At(string path) =>
    _format.On(new LocalMedium(_root, path));
}

/// <summary>
/// A file binding: one <see cref="FileFormat{T, TSelf}"/> joined with one
/// <see cref="Medium{TSelf}"/>. Any format works on any medium, and the
/// binding's capabilities are what its two halves declare, so no type exists
/// per format and medium pair.
/// </summary>
/// <typeparam name="T">The value one file holds.</typeparam>
/// <typeparam name="TFormat">The format half.</typeparam>
/// <typeparam name="TMedium">The medium half.</typeparam>
public sealed record FileBinding<T, TFormat, TMedium>
  : IBinding<T, TFormat, TMedium>,
    IComposedBinding,
    IFileBinding<T>
  where T : notnull
  where TFormat : FileFormat<T, TFormat>
  where TMedium : Medium<TMedium>
{
  /// <summary>Join <paramref name="format"/> and <paramref name="medium"/>.</summary>
  public FileBinding(TFormat format, TMedium medium)
  {
    FormatPart = format ?? throw new ArgumentNullException(nameof(format));
    MediumPart = medium ?? throw new ArgumentNullException(nameof(medium));
  }

  /// <inheritdoc/>
  public TFormat FormatPart { get; private init; }

  /// <inheritdoc/>
  public TMedium MediumPart { get; private init; }

  /// <inheritdoc/>
  public string Format => FormatPart.Format;

  /// <inheritdoc/>
  public BindingTraits Traits => FormatPart.Traits;

  /// <inheritdoc/>
  /// <remarks>None: a file binding resolves no service of its own.</remarks>
  public IReadOnlyList<Validation.Runtime.ServiceDependency> ServiceDependencies => [];

  /// <inheritdoc/>
  public IReadOnlyList<Quality.ResourceCheck> ResourceChecks => [];

  /// <inheritdoc/>
  public Quality.StructuralChecks<T> StructuralChecks => Quality.StructuralChecks<T>.Standard;

  /// <inheritdoc/>
  /// <remarks>The medium's values (its location), then the format's options.</remarks>
  public IReadOnlyDictionary<string, string> Values
  {
    get
    {
      var values = new Dictionary<string, string>(MediumPart.Values);
      foreach (var (key, value) in FormatPart.Options)
        values[key] = value;
      return values;
    }
  }

  /// <inheritdoc/>
  /// <remarks>The medium's keys, then the format's.</remarks>
  public IReadOnlyList<string> AcceptedKeys =>
    MediumPart
      .AcceptedKeys.Concat(FormatPart.AcceptedKeys)
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList();

  /// <inheritdoc cref="IBinding{T, TFormat, TMedium}.WithValues"/>
  public FileBinding<T, TFormat, TMedium> WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    return this with
    {
      FormatPart = FormatPart.WithOptions(values),
      MediumPart = MediumPart.WithValues(values),
    };
  }

  /// <inheritdoc/>
  public IStorageAdapter<T> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    var medium = MediumPart.CreateMedium(context);
    return FormatPart.CreateAdapter(medium, context.WithMedium(medium));
  }

  IBinding<T> IBinding<T>.WithValues(IReadOnlyDictionary<string, string> values) =>
    WithValues(values);

  IBinding<T, TFormat, TMedium> IBinding<T, TFormat, TMedium>.WithValues(
    IReadOnlyDictionary<string, string> values
  ) => WithValues(values);

  BindingContext IComposedBinding.WithLiveMedium(BindingContext context) =>
    context.WithMedium(MediumPart.CreateMedium(context));

  IBinding<T> IFileBinding<T>.On<TOtherMedium>(TOtherMedium medium) =>
    new FileBinding<T, TFormat, TOtherMedium>(FormatPart, medium);
}

/// <summary>
/// A binding whose format half needs a live medium in the context its
/// capability obligations receive.
/// </summary>
internal interface IComposedBinding
{
  /// <summary><paramref name="context"/> carrying this binding's live medium.</summary>
  BindingContext WithLiveMedium(BindingContext context);
}

/// <summary>
/// The receiver for service-backed medium extensions, returned by
/// <see cref="FileFormat{T, TSelf}.Using{TService}"/>. Extension members on
/// it infer <typeparamref name="T"/>, <typeparamref name="TFormat"/> and
/// <typeparamref name="TService"/> from the receiver and join the format
/// with their medium through <see cref="On{TMedium}"/>.
/// </summary>
/// <typeparam name="T">The value the medium holds.</typeparam>
/// <typeparam name="TFormat">The file format.</typeparam>
/// <typeparam name="TService">The DI service the medium uses.</typeparam>
public sealed class ServiceMedium<T, TFormat, TService>
  where T : notnull
  where TFormat : FileFormat<T, TFormat>
  where TService : class
{
  private readonly FileFormat<T, TFormat> _format;

  internal ServiceMedium(FileFormat<T, TFormat> format) => _format = format;

  /// <summary>The service type.</summary>
  public Type ServiceType => typeof(TService);

  /// <summary>Join the format with <paramref name="medium"/>, a medium over the service.</summary>
  public FileBinding<T, TFormat, TMedium> On<TMedium>(TMedium medium)
    where TMedium : Medium<TMedium> => _format.On(medium);
}
