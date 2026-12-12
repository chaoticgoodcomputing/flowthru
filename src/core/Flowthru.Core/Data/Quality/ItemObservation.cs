using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Flowthru.Data.Catalog;

namespace Flowthru.Data.Quality;

/// <summary>
/// One observation declared on an item: a value computed with
/// plain LINQ over the item's rows, or over its value for a single-value
/// item, recorded and reported every time it runs. It never passes, fails or
/// blocks anything. Declared with <c>.Observe(metric: …, label: …)</c>.
/// </summary>
/// <remarks>
/// Unlike a dataset check, an observation's metric isn't streamable, isn't
/// exported to ODCS and is never pushed down to a store: the engine hands it
/// the loaded snapshot that checks and steps share, or a separate read.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
public sealed class ItemObservation<T>
{
  private readonly Func<T, object?> _metric;

  internal ItemObservation(Func<T, object?> metric, string label, CheckAt at, string metricSource)
  {
    _metric = metric ?? throw new ArgumentNullException(nameof(metric));
    Label = label ?? throw new ArgumentNullException(nameof(label));
    Id = CheckIds.FromLabel(label);
    At = at;
    MetricSource = metricSource ?? string.Empty;
  }

  /// <summary>What the value is, e.g. <c>"mean rating"</c>.</summary>
  public string Label { get; }

  /// <summary>The stable id: the kebab-case label (<c>mean-rating</c>).</summary>
  public string Id { get; }

  /// <summary>
  /// The timings the observation asked for with <c>at:</c>;
  /// <see cref="CheckAt.Auto"/> when it asked for none (<see cref="ObservationTimings"/>).
  /// </summary>
  public CheckAt At { get; }

  /// <summary>The metric's source text as written at the call site.</summary>
  public string MetricSource { get; }

  /// <summary>
  /// What a cached value is keyed by, with the item's fingerprint: a hash of
  /// <see cref="Label"/> plus <see cref="MetricSource"/>, like a check's.
  /// </summary>
  public string DefinitionHash => CheckIds.DefinitionHash(Label, MetricSource);

  /// <summary>
  /// Compute the value against <paramref name="value"/>. A deferred LINQ
  /// result is materialized; a metric that throws yields a result carrying
  /// the error instead of a value.
  /// </summary>
  internal ObservationResult Observe(string itemLabel, T value, DateTimeOffset now)
  {
    object? observed;
    try
    {
      observed = ObservationValues.Materialize(_metric(value));
    }
    catch (Exception ex)
    {
      return new ObservationResult(itemLabel, Id, Label, null, null, now)
      {
        Error = $"{ex.GetType().Name}: {ex.Message}",
      };
    }
    return new ObservationResult(
      itemLabel,
      Id,
      Label,
      observed,
      ObservationValues.ToJson(observed),
      now
    );
  }
}

/// <summary>
/// The observations declared on one item, in declaration order. Immutable:
/// adding one returns a new set.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public sealed class ItemObservations<T> : IReadOnlyList<ItemObservation<T>>
{
  private readonly ItemObservation<T>[] _observations;

  private ItemObservations(ItemObservation<T>[] observations)
  {
    _observations = observations;
  }

  /// <summary>No observations.</summary>
  public static ItemObservations<T> Empty { get; } = new([]);

  /// <inheritdoc/>
  public int Count => _observations.Length;

  /// <inheritdoc/>
  public ItemObservation<T> this[int index] => _observations[index];

  /// <summary>This set with <paramref name="observation"/> appended; labels are unique per item.</summary>
  /// <exception cref="ArgumentException">Another observation already has the label's id.</exception>
  internal ItemObservations<T> Add(ItemObservation<T> observation)
  {
    ArgumentNullException.ThrowIfNull(observation);
    if (_observations.FirstOrDefault(o => o.Id == observation.Id) is { } clash)
    {
      throw new ArgumentException(
        $"Observation \"{observation.Label}\" has id '{observation.Id}', which observation "
          + $"\"{clash.Label}\" already uses on this item. Reword one label.",
        nameof(observation)
      );
    }
    return new ItemObservations<T>([.. _observations, observation]);
  }

  /// <summary>
  /// Compute every observation against <paramref name="value"/>, whatever
  /// its timing: how item tests see them. The report holds no check results.
  /// </summary>
  /// <param name="itemLabel">The item's catalog label, for the report.</param>
  /// <param name="value">The item's value.</param>
  public ItemReport Evaluate(string itemLabel, T value)
  {
    ArgumentNullException.ThrowIfNull(value);
    return new ItemReport(itemLabel, [], Observe(itemLabel, value, _ => true, out _));
  }

  /// <summary>
  /// Compute the observations <paramref name="include"/> selects against a
  /// read-only snapshot of <paramref name="value"/>, returned as
  /// <paramref name="evaluated"/> so a caller writes or reads exactly what
  /// was observed. With nothing selected, nothing is enumerated.
  /// </summary>
  internal IReadOnlyList<ObservationResult> Observe(
    string itemLabel,
    T value,
    Func<ItemObservation<T>, bool> include,
    out T evaluated,
    TimeProvider? clock = null
  )
  {
    evaluated = value;
    var selected = _observations.Where(include).ToArray();
    if (selected.Length == 0)
      return [];
    evaluated = ObservationValues.Snapshot(value);
    var now = (clock ?? TimeProvider.System).GetUtcNow();
    var subject = evaluated;
    return selected.Select(o => o.Observe(itemLabel, subject, now)).ToArray();
  }

  /// <inheritdoc/>
  public IEnumerator<ItemObservation<T>> GetEnumerator() =>
    ((IEnumerable<ItemObservation<T>>)_observations).GetEnumerator();

  IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// One observed value. Read through <see cref="ItemReport.Observed{T}"/>
/// or <see cref="Observed{T}"/>.
/// </summary>
/// <param name="ItemLabel">The catalog label of the observed item.</param>
/// <param name="Id">The observation's id.</param>
/// <param name="Label">The observation's label.</param>
/// <param name="Value">
/// The computed value, with a deferred LINQ result materialized; <c>null</c>
/// when the metric threw, or when <see cref="Reused"/> (read the cached
/// value with <see cref="Observed{T}"/>).
/// </param>
/// <param name="Json">The value as JSON, as stored in the check cache; <c>null</c> when the metric threw.</param>
/// <param name="RecordedAt">When the value was computed: for a reused value, when it was first recorded.</param>
public sealed record ObservationResult(
  string ItemLabel,
  string Id,
  string Label,
  object? Value,
  string? Json,
  DateTimeOffset RecordedAt
)
{
  /// <summary>
  /// <c>true</c> when the value came from the check cache: the item's
  /// fingerprint and the observation's definition are unchanged since it was
  /// recorded, so it wasn't recomputed.
  /// </summary>
  public bool Reused { get; init; }

  /// <summary>Why the metric produced no value (it threw); <c>null</c> when it did.</summary>
  public string? Error { get; init; }

  /// <summary>The value as <typeparamref name="TValue"/>.</summary>
  /// <exception cref="InvalidOperationException">The metric threw, so there's no value.</exception>
  /// <exception cref="InvalidCastException">The value isn't a <typeparamref name="TValue"/>.</exception>
  public TValue Observed<TValue>()
  {
    if (Error is not null)
      throw new InvalidOperationException(
        $"Item '{ItemLabel}': observation \"{Label}\" has no value: its metric threw ({Error})."
      );
    if (Value is TValue typed)
      return typed;
    if (Value is null && Json is not null)
    {
      try
      {
        return JsonSerializer.Deserialize<TValue>(Json)!;
      }
      catch (JsonException ex)
      {
        throw new InvalidCastException(
          $"Item '{ItemLabel}': observation \"{Label}\" holds {Json}, which isn't a "
            + $"{typeof(TValue).Name}.",
          ex
        );
      }
    }
    throw new InvalidCastException(
      $"Item '{ItemLabel}': observation \"{Label}\" holds "
        + $"{Value?.GetType().Name ?? "null"}, not {typeof(TValue).Name}."
    );
  }

  /// <summary>The value as printed in run logs and by <c>flowthru check</c>.</summary>
  public string Display =>
    Error is not null ? $"(no value: {Error})"
    : Json is null ? "null"
    : ObservationValues.Display(Json);
}

/// <summary>
/// The timings an observation runs at: the same <c>at:</c> as
/// checks, with an <see cref="CheckAt.Auto"/> that derives where the
/// value describes stored data during a run.
/// </summary>
public static class ObservationTimings
{
  /// <summary>
  /// The <see cref="CheckAt.Auto"/> flag derives <see cref="CheckAt.AfterWrite"/>
  /// for an item the run writes, <see cref="CheckAt.BeforeWrite"/> for a
  /// memory binding, and <see cref="CheckAt.BeforeRead"/> for an input. Like a
  /// check's, it never derives <see cref="CheckAt.OnDemand"/>: an observation
  /// reports in <c>flowthru check</c> when it asks for it
  /// (<c>CheckAt.Auto | CheckAt.OnDemand</c>). The explicit flags are narrowed
  /// like a dataset check's: never a pre-flight sample, which doesn't describe
  /// the stored data.
  /// </summary>
  public static ResolvedTimings Resolve(CheckAt declared, ItemRole role, BindingTraits traits)
  {
    ArgumentNullException.ThrowIfNull(traits);
    var named = CheckTimings.Resolve(
      CheckKind.Dataset,
      CheckTimings.Explicit(declared),
      role,
      traits
    );
    if (!CheckTimings.Derives(declared))
      return named;
    var derived = role switch
    {
      ItemRole.Configuration or ItemRole.Unwritten => CheckAt.BeforeRead,
      ItemRole.Written => CheckAt.AfterWrite,
      ItemRole.Memory => CheckAt.BeforeWrite,
    };
    return named with { At = named.At | derived };
  }

  /// <summary>
  /// Every timing that can happen for an observation on an item in
  /// <paramref name="role"/>: a dataset check's, so never a pre-flight sample.
  /// </summary>
  public static CheckAt Possible(ItemRole role) => CheckTimings.Possible(CheckKind.Dataset, role);
}

/// <summary>
/// Every observation recorded during one run, latest value per item and
/// label, in the order first observed. Ambient for the run, like
/// <see cref="Caching.CheckCache"/>, so loads and saves inside steps record
/// into it.
/// </summary>
public sealed class ObservationLog
{
  private static readonly AsyncLocal<ObservationLog?> Ambient = new();

  private readonly object _gate = new();
  private readonly List<(string Item, string Id)> _order = [];
  private readonly Dictionary<(string Item, string Id), ObservationResult> _latest = new();

  /// <summary>The log of the run executing on this logical call context, if any.</summary>
  public static ObservationLog? Current => Ambient.Value;

  /// <summary>
  /// Make <paramref name="log"/> the <see cref="Current"/> one; disposing the
  /// result restores the previous one.
  /// </summary>
  public static IDisposable Use(ObservationLog? log)
  {
    var previous = Ambient.Value;
    Ambient.Value = log;
    return new Restore(previous);
  }

  /// <summary>Record <paramref name="results"/>, replacing earlier values of the same observations.</summary>
  public void Add(IEnumerable<ObservationResult> results)
  {
    ArgumentNullException.ThrowIfNull(results);
    lock (_gate)
    {
      foreach (var result in results)
      {
        var key = (result.ItemLabel, result.Id);
        if (!_latest.ContainsKey(key))
          _order.Add(key);
        _latest[key] = result;
      }
    }
  }

  /// <summary>Every recorded observation's latest value.</summary>
  public IReadOnlyList<ObservationResult> All
  {
    get
    {
      lock (_gate)
      {
        return _order.Select(k => _latest[k]).ToArray();
      }
    }
  }

  private sealed class Restore(ObservationLog? previous) : IDisposable
  {
    public void Dispose() => Ambient.Value = previous;
  }
}

/// <summary>Snapshots, materialization and JSON for observed values.</summary>
internal static class ObservationValues
{
  private static readonly ConcurrentDictionary<Type, Func<object, object>?> Snapshotters = new();
  private static readonly ConcurrentDictionary<Type, Func<object, object>?> Materializers = new();

  /// <summary>
  /// A read-only, materialized copy of a row item's value, so every metric
  /// reads the same rows and a lazy sequence is enumerated once. Any other
  /// value is returned as is.
  /// </summary>
  internal static T Snapshot<T>(T value)
  {
    if (value is null || value is IList)
      return value;
    var snapshot = Snapshotters.GetOrAdd(typeof(T), RowSnapshotter);
    return snapshot is null ? value : (T)snapshot(value);
  }

  // Only for an item declared as IEnumerable<TRow>: the snapshot must still
  // be a T.
  private static Func<object, object>? RowSnapshotter(Type type) =>
    type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>)
      ? Compile(nameof(SnapshotRows), type.GetGenericArguments()[0])
      : null;

  private static object SnapshotRows<TRow>(object rows) =>
    Array.AsReadOnly(((IEnumerable<TRow>)rows).ToArray());

  /// <summary>
  /// <paramref name="value"/> with a deferred sequence (a LINQ result that
  /// isn't a collection) copied into a <see cref="List{T}"/>, so the value
  /// doesn't change or re-run when read later.
  /// </summary>
  internal static object? Materialize(object? value)
  {
    if (value is null or string || value is not IEnumerable)
      return value;
    var materialize = Materializers.GetOrAdd(value.GetType(), SequenceMaterializer);
    return materialize is null ? value : materialize(value);
  }

  private static Func<object, object>? SequenceMaterializer(Type type)
  {
    var sequence = type.GetInterfaces()
      .Concat(type.IsInterface ? [type] : [])
      .FirstOrDefault(i =>
        i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>)
      );
    if (sequence is null)
      return null;
    // A public collection type (List, HashSet, an array…) already holds its
    // items; LINQ's iterators are internal types and may still be deferred.
    var isPublic = type.IsPublic || type.IsNestedPublic || type.IsArray;
    if (
      isPublic
      && type.GetInterfaces()
        .Any(i =>
          i.IsGenericType
          && (
            i.GetGenericTypeDefinition() == typeof(IReadOnlyCollection<>)
            || i.GetGenericTypeDefinition() == typeof(ICollection<>)
          )
        )
    )
      return null;
    return Compile(nameof(ToList), sequence.GetGenericArguments()[0]);
  }

  private static object ToList<TItem>(object sequence) => ((IEnumerable<TItem>)sequence).ToList();

  private static Func<object, object> Compile(string method, Type argument) =>
    typeof(ObservationValues)
      .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
      .MakeGenericMethod(argument)
      .CreateDelegate<Func<object, object>>();

  /// <summary>The value as JSON; its text when it can't be serialized.</summary>
  internal static string ToJson(object? value)
  {
    if (value is null)
      return "null";
    try
    {
      return JsonSerializer.Serialize(value, value.GetType());
    }
    catch (Exception ex)
      when (ex is NotSupportedException or JsonException or InvalidOperationException)
    {
      return JsonSerializer.Serialize(Convert.ToString(value, CultureInfo.InvariantCulture));
    }
  }

  /// <summary>
  /// <paramref name="json"/> for a person: a string without its quotes; a
  /// key/value sequence (a dictionary, <c>CountBy</c>'s pairs, two-field rows)
  /// as <c>Mars 412, Moon 398</c>; a list of scalars comma-separated; anything
  /// else as compact JSON. The check cache keeps the JSON.
  /// </summary>
  internal static string Display(string json)
  {
    try
    {
      using var document = JsonDocument.Parse(json);
      var root = document.RootElement;
      return root.ValueKind switch
      {
        JsonValueKind.Object when !root.EnumerateObject().Any() => json,
        JsonValueKind.Array when root.GetArrayLength() == 0 => json,
        JsonValueKind.Object when root.EnumerateObject().All(p => IsScalar(p.Value)) => string.Join(
          ", ",
          root.EnumerateObject().Select(p => $"{p.Name} {Scalar(p.Value)}")
        ),
        JsonValueKind.Array when root.EnumerateArray().All(IsScalar) => string.Join(
          ", ",
          root.EnumerateArray().Select(Scalar)
        ),
        JsonValueKind.Array when root.EnumerateArray().All(IsPair) => string.Join(
          ", ",
          root.EnumerateArray()
            .Select(e => string.Join(" ", e.EnumerateObject().Select(p => Scalar(p.Value))))
        ),
        _ when IsScalar(root) => Scalar(root),
        _ => json,
      };
    }
    catch (JsonException)
    {
      return json;
    }
  }

  private static bool IsScalar(JsonElement element) =>
    element.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array);

  // A key and its value: a KeyValuePair, or any row of two scalar fields.
  private static bool IsPair(JsonElement element) =>
    element.ValueKind == JsonValueKind.Object
    && element.EnumerateObject().Count() == 2
    && element.EnumerateObject().All(p => IsScalar(p.Value));

  private static string Scalar(JsonElement element) =>
    element.ValueKind == JsonValueKind.String ? element.GetString() ?? "" : element.GetRawText();
}
