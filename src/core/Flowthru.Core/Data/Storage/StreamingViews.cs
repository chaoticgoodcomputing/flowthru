namespace Flowthru.Data.Storage;

/// <summary>An adapter that can say whether its streaming view works.</summary>
internal interface IStreamsReads
{
  /// <summary><c>true</c> when the adapter's streaming view can open.</summary>
  bool StreamsReads { get; }
}

/// <summary>
/// The engine's probe for a streaming view on an adapter, for items built
/// without a declaration (direct factories, hand-built items) and the
/// engine's own fallbacks (bulk transfer, sampled pre-flight).
/// </summary>
internal static class StreamingViews
{
  /// <summary>
  /// <paramref name="adapter"/>'s working streaming view, or <c>null</c>.
  /// </summary>
  public static ISupportsStreamingView<TRow>? Of<TRow>(object? adapter)
    where TRow : notnull =>
    adapter is ISupportsStreamingView<TRow> view
    && adapter is not IStreamsReads { StreamsReads: false }
      ? view
      : null;
}
