using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A binding description: where and how an item is stored, as inspectable
/// data. Returned by <see cref="BindingBuilder{T}"/> members inside
/// <see cref="ItemAnchor{T, TEnv}.Bind"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Core invariant.</b> Constructing, inspecting, or
/// re-valuing a description performs no I/O and resolves no services. Only
/// <see cref="CreateAdapter"/> does, and Core calls it once, for the selected
/// environment's description, after configuration overrides and the data root
/// have been applied (<see cref="BindingContext.Resolve{T}"/>).
/// </para>
/// <para>
/// <b>Extension surface.</b> Format and store extensions add members to
/// <see cref="BindingBuilder{T}"/> that return their own
/// <see cref="IBinding{T}"/> records. Every value an operator may need to
/// repoint without a rebuild goes in <see cref="Values"/>, keyed by its
/// configuration key (see <see cref="BindingKeys"/>).
/// </para>
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
public interface IBinding<T>
  where T : notnull
{
  /// <summary>
  /// Canonical lowercase name of the format or store (<c>"memory"</c>,
  /// <c>"csv"</c>, …).
  /// </summary>
  string Format { get; }

  /// <summary>
  /// The description's configurable values, keyed by configuration key.
  /// <c>Flowthru:Catalog:&lt;Label&gt;:&lt;Key&gt;</c> in configuration
  /// overrides the value of <c>&lt;Key&gt;</c>.
  /// </summary>
  IReadOnlyDictionary<string, string> Values { get; }

  /// <summary>
  /// Every configuration key <see cref="WithValues"/> reads, whether or not
  /// it is set: the keys an operator may write under
  /// <c>Flowthru:Catalog:&lt;Label&gt;</c>. A list option is named once, by
  /// its bare key (<c>NullValues</c>, not <c>NullValues:0</c>). A file
  /// binding's keys are its medium's and its format's together. Pre-flight
  /// fails a configured key that isn't one of them (FT3017), so a key
  /// missing from this list can never be overridden.
  /// </summary>
  IReadOnlyList<string> AcceptedKeys { get; }

  /// <summary>
  /// A copy of this description with <paramref name="values"/> in place of
  /// <see cref="Values"/>. Keys outside <see cref="AcceptedKeys"/> are ignored.
  /// </summary>
  IBinding<T> WithValues(IReadOnlyDictionary<string, string> values);

  /// <summary>
  /// The services <see cref="CreateAdapter"/> resolves from
  /// <see cref="BindingContext.Services"/>. A description built after
  /// <see cref="BindingBuilder{T}.Using{TService}"/> names its service here; a
  /// description that resolves none gives an empty list.
  /// </summary>
  IReadOnlyList<ServiceDependency> ServiceDependencies { get; }

  /// <summary>
  /// Checks on the shared resources this description reads and writes
  /// through, built with <c>Resource.Of(dependency).Using&lt;THandle&gt;().Check(…)</c>.
  /// Pre-flight runs each (resource, label) once however many
  /// items contribute it. A description with no shared resource gives an
  /// empty list.
  /// </summary>
  IReadOnlyList<Quality.ResourceCheck> ResourceChecks { get; }

  /// <summary>
  /// The built-in checks the description contributes for its items:
  /// exists, conforms to the schema, every row deserializes, and write target
  /// reachable, answered by the adapter's probes. Most descriptions give
  /// <see cref="Quality.StructuralChecks{T}.Standard"/>; a store whose probes
  /// report harmless findings moves them into checks of their own.
  /// </summary>
  Quality.StructuralChecks<T> StructuralChecks { get; }

  /// <summary>
  /// The traits that decide when the item's checks run: write
  /// mode, a lossy round trip, memory, read-only.
  /// <see cref="BindingTraits.Default"/> is an overwriting, lossless store.
  /// </summary>
  BindingTraits Traits { get; }

  /// <summary>
  /// Build the live storage adapter for this (already resolved) description.
  /// The only member allowed to touch I/O or services.
  /// </summary>
  IStorageAdapter<T> CreateAdapter(BindingContext context);
}

/// <summary>
/// A binding description seen as its two halves: the <b>format</b> (how
/// values become bytes) and the <b>medium</b> (where the bytes live). A file
/// binding (<see cref="FileBinding{T, TFormat, TMedium}"/>) holds a format
/// and a medium; a store (<see cref="StoreBinding{T, TSelf}"/>) is both, and
/// fills both halves with itself.
/// </summary>
/// <remarks>
/// Both halves are covariant, so a binding converts to
/// <c>IBinding&lt;T, F, M&gt;</c> exactly when its format half converts to
/// <c>F</c> and its medium half to <c>M</c>. An anchor's opt-ins
/// (<c>.Streamable()</c>, <c>.Staged()</c>, …) build <c>F</c> and <c>M</c>
/// as intersections (<see cref="IAnd{A, B}"/>) of the capabilities each half
/// needs, and its <c>Bind</c> takes a delegate returning this type, so the
/// compiler checks every arm.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TFormat">The format half's type.</typeparam>
/// <typeparam name="TMedium">The medium half's type.</typeparam>
public interface IBinding<T, out TFormat, out TMedium> : IBinding<T>
  where T : notnull
{
  /// <summary>The format half.</summary>
  TFormat FormatPart { get; }

  /// <summary>The medium half.</summary>
  TMedium MediumPart { get; }

  /// <summary>
  /// A copy with <paramref name="values"/> applied. Configuration changes a
  /// binding's values, never its halves' types, so a capability fixed in code
  /// survives every override.
  /// </summary>
  new IBinding<T, TFormat, TMedium> WithValues(IReadOnlyDictionary<string, string> values);
}

/// <summary>
/// Configuration keys shared across binding descriptions.
/// </summary>
public static class BindingKeys
{
  /// <summary>
  /// A file or URI location. A relative value resolves against the data root
  /// registered with <c>UseDataRoot(…)</c>.
  /// </summary>
  public const string Path = "Path";
}

/// <summary>
/// Encoding helpers for <see cref="IBinding{T}.Values"/>.
/// </summary>
/// <remarks>
/// A list-valued option is stored the way .NET configuration stores an
/// array: one entry per element, keyed <c>&lt;Key&gt;:0</c>,
/// <c>&lt;Key&gt;:1</c>, … So a JSON array in <c>appsettings.json</c>
/// (<c>"NullValues": ["", "NA"]</c>) or indexed environment variables
/// (<c>Flowthru__Catalog__Rows__NullValues__0</c>) override it. A configured
/// list replaces the code's list as a whole. A single value under the bare
/// key (<c>"NullValues": "NA"</c>) is a one-element list. Configuration can't
/// express an empty list.
/// </remarks>
public static class BindingValues
{
  /// <summary>The entries that describe <paramref name="list"/> under <paramref name="key"/>.</summary>
  public static IEnumerable<KeyValuePair<string, string>> List(
    string key,
    IReadOnlyList<string> list
  )
  {
    ArgumentNullException.ThrowIfNull(key);
    ArgumentNullException.ThrowIfNull(list);
    for (var i = 0; i < list.Count; i++)
    {
      yield return new KeyValuePair<string, string>(
        $"{key}:{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
        list[i]
      );
    }
  }

  /// <summary>
  /// The list stored under <paramref name="key"/> in <paramref name="values"/>,
  /// ordered by index; a single value under the bare key is a one-element
  /// list; <c>null</c> when there is neither.
  /// </summary>
  public static IReadOnlyList<string>? GetList(
    IReadOnlyDictionary<string, string> values,
    string key
  )
  {
    ArgumentNullException.ThrowIfNull(values);
    ArgumentNullException.ThrowIfNull(key);
    var prefix = key + ":";
    var entries = new List<(int Index, string Value)>();
    foreach (var (k, v) in values)
    {
      if (
        k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && int.TryParse(
          k.AsSpan(prefix.Length),
          System.Globalization.NumberStyles.None,
          System.Globalization.CultureInfo.InvariantCulture,
          out var index
        )
      )
      {
        entries.Add((index, v));
      }
    }
    if (entries.Count > 0)
      return entries.OrderBy(e => e.Index).Select(e => e.Value).ToList();
    return values.TryGetValue(key, out var single) ? new[] { single } : null;
  }

  /// <summary>
  /// Parse the boolean option <paramref name="key"/>, ignoring surrounding
  /// whitespace and case.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// <paramref name="text"/> isn't <c>true</c> or <c>false</c>; the message names <paramref name="key"/>.
  /// </exception>
  public static bool ParseBool(string key, string text)
  {
    ArgumentNullException.ThrowIfNull(key);
    ArgumentNullException.ThrowIfNull(text);
    return bool.TryParse(text.Trim(), out var value)
      ? value
      : throw Malformed(key, text, "true or false");
  }

  /// <summary>Parse the option <paramref name="key"/> as an integer of at least 1.</summary>
  /// <exception cref="InvalidOperationException">
  /// <paramref name="text"/> isn't a positive integer; the message names <paramref name="key"/>.
  /// </exception>
  public static int ParsePositiveInt(string key, string text)
  {
    ArgumentNullException.ThrowIfNull(key);
    ArgumentNullException.ThrowIfNull(text);
    return
      int.TryParse(
        text.Trim(),
        System.Globalization.NumberStyles.Integer,
        System.Globalization.CultureInfo.InvariantCulture,
        out var value
      )
      && value >= 1
      ? value
      : throw Malformed(key, text, "a positive integer");
  }

  /// <summary>
  /// The error for a configured option whose <paramref name="text"/> isn't
  /// <paramref name="expected"/>, naming <paramref name="key"/>. For a parse
  /// the shared helpers don't cover (an enum, a non-blank string).
  /// </summary>
  public static InvalidOperationException Malformed(string key, string text, string expected)
  {
    ArgumentNullException.ThrowIfNull(key);
    ArgumentNullException.ThrowIfNull(expected);
    return new InvalidOperationException(
      $"Binding option '{key}' has the value '{text}', which isn't {expected}."
    );
  }
}

/// <summary>
/// The receiver of <see cref="ItemAnchor{T, TEnv}.Bind"/>'s delegate. Its
/// members, and the extension members format packages add to it, return
/// <see cref="IBinding{T}"/> descriptions.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public sealed class BindingBuilder<T>
  where T : notnull
{
  internal static BindingBuilder<T> Instance { get; } = new();

  private BindingBuilder() { }

  /// <summary>Keep the item in process memory for the run.</summary>
  public MemoryBinding<T> Memory() => MemoryBinding<T>.Instance;

  /// <summary>
  /// Name the DI service a service-backed binding reads and writes through:
  /// <c>b.Using&lt;SpaceflightsDbContext&gt;().EFCoreQuery()</c>. The service
  /// is only resolved when the selected environment's description builds its
  /// adapter.
  /// </summary>
  /// <remarks>
  /// The service is named here rather than on the store member
  /// (<c>b.EFCoreQuery&lt;TContext&gt;()</c>) because a C# 14 extension
  /// member called with explicit type arguments must be given every type
  /// argument, including the row type.
  /// </remarks>
  public ServiceBinding<T, TService> Using<TService>()
    where TService : class => ServiceBinding<T, TService>.Instance;
}

/// <summary>
/// The receiver for service-backed store extensions, returned by
/// <see cref="BindingBuilder{T}.Using{TService}"/>. Extension members on it
/// infer <typeparamref name="T"/> and <typeparamref name="TService"/> from the
/// receiver and return a store's description.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TService">The DI service the binding uses.</typeparam>
public sealed class ServiceBinding<T, TService>
  where T : notnull
  where TService : class
{
  internal static ServiceBinding<T, TService> Instance { get; } = new();

  private ServiceBinding() { }

  /// <summary>The service type.</summary>
  public Type ServiceType => typeof(TService);

  /// <summary>
  /// The service named in <c>Using&lt;TService&gt;()</c>, as a dependency. A
  /// store's <see cref="IBinding{T}.ServiceDependencies"/> declare the services
  /// its adapter actually resolves, which can differ: an EF Core store names
  /// the context but resolves, and declares, its context factory.
  /// </summary>
  public ServiceDependency Dependency => ServiceDependency.Of<TService>();
}

/// <summary>
/// In-memory binding: the value lives in process memory for the run. It is
/// also the binding of an item declared with no <c>.Bind</c>.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public sealed record MemoryBinding<T> : IBinding<T>
  where T : notnull
{
  internal static MemoryBinding<T> Instance { get; } = new();

  private MemoryBinding() { }

  /// <inheritdoc/>
  public string Format => "memory";

  /// <inheritdoc/>
  public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

  /// <inheritdoc/>
  /// <remarks>None: memory has nothing to configure.</remarks>
  public IReadOnlyList<string> AcceptedKeys => [];

  /// <inheritdoc/>
  public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  /// <inheritdoc/>
  public IReadOnlyList<Quality.ResourceCheck> ResourceChecks => [];

  /// <inheritdoc/>
  public Quality.StructuralChecks<T> StructuralChecks => Quality.StructuralChecks<T>.Standard;

  /// <inheritdoc/>
  public BindingTraits Traits => BindingTraits.Memory;

  /// <inheritdoc/>
  public IStorageAdapter<T> CreateAdapter(BindingContext context) => new MemoryStorageAdapter<T>();
}
