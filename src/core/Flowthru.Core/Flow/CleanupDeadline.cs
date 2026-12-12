namespace Flowthru.Flow;

/// <summary>
/// The token cleanup and durable saves run under: never the operation's own,
/// which Ctrl-C cancels just when a staged write must still be discarded and
/// an invalid mark must still be saved, but a bounded timeout so a store that
/// hangs can't hold the process.
/// </summary>
internal static class CleanupDeadline
{
  /// <summary>How long one cleanup or save may take.</summary>
  internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

  /// <summary>A fresh deadline, <see cref="Timeout"/> from now; dispose it when done.</summary>
  internal static CancellationTokenSource Start() => new(Timeout);

  /// <summary>
  /// Discard <paramref name="staged"/> under a fresh deadline, whatever the
  /// write's token says, then fail with <paramref name="failed"/>: a staged
  /// write that failed or was cancelled part-way leaves nothing staged.
  /// </summary>
  internal static FlowIO<T> DiscardThenFail<T>(
    Data.Storage.IStagedMedium staged,
    RuntimeError failed
  ) =>
    FlowIO
      .LiftAsync(
        async _ =>
        {
          using var deadline = Start();
          return await staged.Discard().Run(deadline.Token).ConfigureAwait(false);
        },
        source: "CleanupDeadline.DiscardThenFail"
      )
      .Bind(_ => FlowIO.Fail<T>(failed));
}
