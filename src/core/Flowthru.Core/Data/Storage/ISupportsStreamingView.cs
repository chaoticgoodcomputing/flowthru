using Flowthru.Prelude;

namespace Flowthru.Data.Storage;

/// <summary>
/// Capability seam for the streaming catalog view: a composed storage adapter
/// whose format can stream can hand out a deferred <see cref="FlowSource{TRow}"/>
/// over its rows — the source that
/// <c>IItem&lt;IEnumerable&lt;TRow&gt;&gt;.AsStream()</c> wraps. The underlying
/// byte source is acquired on the first pull and released on every exit path.
/// </summary>
/// <remarks>
/// A binding with the <c>Flowthru.Data.Catalog.IStreamableBinding&lt;TRow&gt;</c>
/// capability builds one; that the binding streams is decided by its type, at
/// compile time, not by a flag on the view.
/// </remarks>
/// <typeparam name="TRow">The row type produced by the stream.</typeparam>
public interface ISupportsStreamingView<TRow>
  where TRow : notnull
{
  /// <summary>
  /// Build a deferred <see cref="FlowSource{TRow}"/> over this adapter's medium
  /// and reader. Nothing is opened until the source is compiled and run.
  /// </summary>
  FlowSource<TRow> OpenStreamingSource();
}
