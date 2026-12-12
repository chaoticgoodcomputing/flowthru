using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flowthru.Data.Storage;

/// <summary>
/// The writes one step's save stages together, from its first
/// <see cref="ISupportsStagedWrite{T}.Stage"/> until its last publish or
/// discard (<c>AfterWrite</c>). Lets stagers over one store share
/// what they hold open between staging and publishing.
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
/// ends, disposing every shared resource whether or not it was published or
/// discarded. Outside a save, <see cref="Current"/> is <c>null</c> and a
/// stager holds its own resources. A test of a stager opens one itself with
/// <see cref="Begin"/>.
/// </para>
/// <para>
/// It is read from the call context, not passed in, because it reaches a
/// store through <see cref="IStorageAdapter{T}.Save"/> and
/// <see cref="ISupportsStagedWrite{T}.Stage"/>, which every storage extension
/// implements, while only a store that admits one writer at a time needs it.
/// The engine opens it explicitly around each save, so no store's behaviour
/// depends on anything outside that save.
/// </para>
/// </remarks>
public sealed class StagedWriteSession : IAsyncDisposable
{
  private static readonly AsyncLocal<StagedWriteSession?> Ambient = new();

  private readonly Dictionary<object, IAsyncDisposable> _shared = [];
  private readonly object _gate = new();
  private readonly ILogger _logger;
  private readonly StagedWriteSession? _outer;
  private int _closed;

  private StagedWriteSession(ILogger logger, StagedWriteSession? outer)
  {
    _logger = logger;
    _outer = outer;
  }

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
  /// Open a session for the calling flow of execution, as the engine does
  /// around each save: the writes staged after it, until it is disposed, share
  /// what their stores hold open. Call it from the method that stages (a test
  /// included), so the session flows into its stagers and is gone once that
  /// method returns.
  /// </summary>
  /// <param name="logger">Where a shared resource that fails to close is logged; none by default.</param>
  /// <example>
  /// <code>
  /// await using var session = StagedWriteSession.Begin();
  /// var first = await stager.Stage(a).Run();
  /// var second = await stager.Stage(b).Run(); // joins the first's transaction
  /// </code>
  /// </example>
  public static StagedWriteSession Begin(ILogger? logger = null)
  {
    var session = new StagedWriteSession(logger ?? NullLogger.Instance, Ambient.Value);
    Ambient.Value = session;
    return session;
  }

  /// <summary>
  /// Dispose every shared resource and leave the session. A resource that
  /// fails to close is logged, not thrown: the save it served is over.
  /// </summary>
  public ValueTask DisposeAsync()
  {
    // Left here, not in the async close, so the caller's flow sees it.
    if (ReferenceEquals(Ambient.Value, this))
      Ambient.Value = _outer;
    return Interlocked.Exchange(ref _closed, 1) == 1 ? ValueTask.CompletedTask : CloseAsync();
  }

  private async ValueTask CloseAsync()
  {
    IAsyncDisposable[] shared;
    lock (_gate)
    {
      shared = [.. _shared.Values];
      _shared.Clear();
    }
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
      _logger.LogWarning(
        "Closing a staged-write session failed: {Errors}",
        string.Join("; ", errors.Select(e => e.Message))
      );
    }
  }
}
