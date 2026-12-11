namespace Flowthru.Data.Storage;

/// <summary>
/// Optional capability: a storage adapter that says whether its store admits
/// one writer at a time, and which store that is. A staged write into such a
/// store (a SQLite transaction) holds its only write lock until it is
/// published or discarded, so every other write to it waits. A step whose
/// save stages some writes into one such store and writes others to it
/// directly would wait on itself, so pre-flight refuses it (FT3025). A step
/// may stage all of its writes into the store, or none.
/// </summary>
public interface IHasSingleWriterStore
{
  /// <summary>
  /// The identity of the single-writer store this adapter writes: equal for
  /// every adapter over the same store, whichever factory or connection
  /// built it, and different for different stores. <c>null</c> when the
  /// store admits concurrent writers (a pooled database server). Read from
  /// configuration with no I/O, and the same on every read. Messages show it
  /// as it is, so it names the store the way a user would
  /// (<c>SQLite database '/data/shop.db'</c>).
  /// </summary>
  string? SingleWriterStore { get; }
}
