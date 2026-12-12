using System.Text.Json.Serialization;

namespace Flowthru.State;

/// <summary>How an operation holds a recorded-metadata document's state lock.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StateLockMode>))]
public enum StateLockMode
{
  /// <summary>
  /// Alongside other shared holders: runs, whose saves of the same document
  /// merge and take turns through the lock's writer slot.
  /// </summary>
  Shared,

  /// <summary>
  /// Alone: <c>flowthru check</c>, <c>migrate --apply</c>, <c>clean --apply</c>
  /// and <c>clean adopt</c>, which judge or rewrite state no run may change
  /// meanwhile.
  /// </summary>
  Exclusive,
}

/// <summary>An operation holding a recorded-metadata document's state lock.</summary>
/// <param name="Id">The holder's id, which <c>flowthru unlock</c> takes to break the lock.</param>
/// <param name="Mode">Shared or exclusive.</param>
/// <param name="Operation">What holds it: <c>run</c>, <c>check</c>, <c>migrate</c>, <c>clean</c> or <c>adopt</c>.</param>
/// <param name="Host">The machine the operation runs on.</param>
/// <param name="ProcessId">The operation's process id on that machine.</param>
/// <param name="AcquiredAt">When it took the lock.</param>
/// <param name="ExpiresAt">
/// When the lock lapses unless the holder renews it, which a live holder
/// does well before then. Once past, another operation may take over.
/// </param>
public sealed record StateLockHolder(
  string Id,
  StateLockMode Mode,
  string Operation,
  string Host,
  int ProcessId,
  DateTimeOffset AcquiredAt,
  DateTimeOffset ExpiresAt
)
{
  /// <summary>The holder, as messages name it.</summary>
  public string Describe() =>
    $"{Operation} {Id} ({Mode.ToString().ToLowerInvariant()}, process {ProcessId} on {Host}, "
    + $"since {AcquiredAt:u}, expires {ExpiresAt:u})";
}

/// <summary>The writer slot of a state lock: the shared holder saving the document now.</summary>
/// <param name="Id">The saving holder's id.</param>
/// <param name="ExpiresAt">When the slot frees itself if the saver never releases it.</param>
public sealed record StateLockWriter(string Id, DateTimeOffset ExpiresAt);
