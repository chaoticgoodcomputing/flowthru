namespace Flowthru.Data.Catalog;

/// <summary>How a binding's save treats what the store already holds.</summary>
public enum WriteMode
{
  /// <summary>The save replaces the stored data.</summary>
  Overwrite = 0,

  /// <summary>The save adds rows after the stored ones.</summary>
  Append = 1,

  /// <summary>The save upserts rows into the stored ones.</summary>
  Merge = 2,
}

/// <summary>
/// The facts about a binding description that decide when its item's checks
/// run (ADR 0013): its write mode, whether it can stage a write, whether its
/// format's round trip can change values, and whether it lives in memory.
/// Reported by <see cref="IBinding{T}.Traits"/>, without I/O.
/// </summary>
/// <remarks>
/// A save that appends or merges, or a format that loses information, makes
/// what is stored differ from what the step returned, so <c>Auto</c> checks
/// also run <c>AfterWrite</c>. A binding that stages writes (temp file then
/// rename, transaction then commit) can withhold a write whose
/// <c>AfterWrite</c> check fails.
/// </remarks>
public sealed record BindingTraits
{
  /// <summary>An overwriting, lossless, unstaged store binding.</summary>
  public static BindingTraits Default { get; } = new();

  /// <summary>The traits of an in-memory binding.</summary>
  public static BindingTraits Memory { get; } = new() { InMemory = true };

  /// <summary>How a save treats stored data. Default <see cref="WriteMode.Overwrite"/>.</summary>
  public WriteMode WriteMode { get; init; } = WriteMode.Overwrite;

  /// <summary>
  /// <c>true</c> when the binding can stage a write and promote it later, so
  /// a failed <c>AfterWrite</c> check leaves the previous data in place.
  /// </summary>
  public bool StagesWrites { get; init; }

  /// <summary>
  /// <c>true</c> when the format's round trip can change values (CSV loses
  /// decimal precision and the null-versus-empty distinction). Declared by
  /// the format extension, not by the catalog author.
  /// </summary>
  public bool LossyRoundTrip { get; init; }

  /// <summary><c>true</c> when the value lives in process memory for the run.</summary>
  public bool InMemory { get; init; }

  /// <summary>
  /// Why the binding can't be written, or <c>null</c> when it can. Set when
  /// the Catalog Developer chose a binding that reads only part of its store
  /// (an EF Core table filtered with <c>WithQuery</c>), so a save would
  /// replace data the item doesn't show. Hermetic pre-flight fails a flow
  /// that writes such an item.
  /// </summary>
  public string? ReadOnlyReason { get; init; }
}

/// <summary>
/// An item that knows the traits of the binding it was declared with, so the
/// engine can resolve check timings without knowing the item's type.
/// </summary>
public interface IHasBindingTraits
{
  /// <summary>The traits of the item's binding in the selected environment.</summary>
  BindingTraits BindingTraits { get; }
}
