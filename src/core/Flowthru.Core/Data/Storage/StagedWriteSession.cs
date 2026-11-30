namespace Flowthru.Data.Storage;

/// <summary>
/// The writes one step's save stages together, from its first
/// <see cref="ISupportsStagedWrite{T}.Stage"/> to its last promotion or
/// discard (ADR 0013's <c>AfterWrite</c>). Lets stagers over one store share
/// what they hold open between staging and promotion.
/// </summary>
/// <remarks>
/// <para>
/// A store that admits one writer at a time (a SQLite file) can't hold two
/// staged writes open side by side: the second blocks on the first. Its
/// stagers keep one shared resource here (the database's transaction), keyed
/// by the store, and every output of the save stages into it.
/// </para>
/// <para>
/// The engine opens a session around each save and closes it when the save
/// ends, disposing every shared resource whether or not it was promoted or
/// discarded. Outside a save, <see cref="Current"/> is <c>null</c> and a
/// stager holds its own resources.
/// </para>
/// </remarks>
public sealed class StagedWriteSession
{
  private static readonly AsyncLocal<StagedWriteSession?> Ambient = new();

  private readonly Dictionary<object, IAsyncDisposable> _shared = [];
  private readonly object _gate = new();

  private StagedWriteSession() { }

  /// <summary>The session of the save in progress; <c>null</c> outside one.</summary>
  public static StagedWriteSession? Current => Ambient.Value;

  /// <summary>
  /// The resource shared under <paramref name="key"/>, created by
  /// <paramref name="create"/> the first time it's asked for. Disposed when
  /// the session closes.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// A resource of another type is already shared under <paramref name="key"/>.
  /// </exception>
  public TShared GetOrAdd<TShared>(object key, Func<TShared> create)
    where TShared : class, IAsyncDisposable
  {
    ArgumentNullException.ThrowIfNull(key);
    ArgumentNullException.ThrowIfNull(create);
    lock (_gate)
    {
      if (_shared.TryGetValue(key, out var existing))
      {
        return existing as TShared
          ?? throw new InvalidOperationException(
            $"The staged-write session already shares a {existing.GetType().Name} under '{key}'."
          );
      }
      var created = create();
      _shared[key] = created;
      return created;
    }
  }

  /// <summary>
  /// Open a session for the calling flow of execution. Call from the async
  /// method that saves, so the session flows into its stagers and is gone
  /// once it returns.
  /// </summary>
  internal static StagedWriteSession Open()
  {
    var session = new StagedWriteSession();
    Ambient.Value = session;
    return session;
  }

  /// <summary>Dispose every shared resource and leave the session.</summary>
  internal async Task CloseAsync()
  {
    IAsyncDisposable[] shared;
    lock (_gate)
    {
      shared = [.. _shared.Values];
      _shared.Clear();
    }
    if (ReferenceEquals(Ambient.Value, this))
      Ambient.Value = null;
    List<Exception>? errors = null;
    foreach (var resource in shared)
    {
      try
      {
        await resource.DisposeAsync().ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        (errors ??= []).Add(ex);
      }
    }
    if (errors is not null)
    {
      System.Diagnostics.Trace.TraceWarning(
        $"Closing a staged-write session failed: {string.Join("; ", errors.Select(e => e.Message))}"
      );
    }
  }
}
