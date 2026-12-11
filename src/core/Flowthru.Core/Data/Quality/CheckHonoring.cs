using Flowthru.Data.Catalog;

namespace Flowthru.Data.Quality;

/// <summary>
/// How one use of an item touches its stored data. It follows from the view
/// the Flow Developer passes to a step: the item itself reads or writes the
/// whole value, <c>.AsStream()</c> pulls rows, and an in-place view lets an
/// engine work on the stored data directly.
/// </summary>
public abstract record AccessPath
{
  private AccessPath() { }

  /// <summary>The item itself: the whole value is loaded or saved.</summary>
  public sealed record InMemory : AccessPath;

  /// <summary><c>.AsStream()</c>: rows are pulled one batch at a time.</summary>
  public sealed record Streamed : AccessPath;

  /// <summary>An in-place view: an engine reads or writes the stored data directly.</summary>
  public sealed record InPlace : AccessPath;
}

/// <summary>How a check at one timing is carried out on one access path.</summary>
public abstract record Honoring
{
  private Honoring() { }

  /// <summary>Judged on the data as it passes: the loaded value, or the rows as they're pulled.</summary>
  public sealed record Inline : Honoring;

  /// <summary>Judged by a separate read of the stored data, which costs one more pass.</summary>
  public sealed record SeparateRead : Honoring;

  /// <summary>
  /// Judged before the data takes effect: the write goes to a stage, and is
  /// promoted only if the check passes. On a streamed read, the step's
  /// staged outputs are discarded if the verdict at the end of the stream
  /// fails.
  /// </summary>
  public sealed record Staged : Honoring;

  /// <summary>This access path can't honor the check at this timing.</summary>
  /// <param name="Reason">Why, and what would make it honorable.</param>
  public sealed record Unsupported(string Reason) : Honoring;
}

/// <summary>
/// What Core needs from an item to judge its checks: the checks and
/// observations it declares, and the access path of this use. Only a
/// declared catalog item carries checks; a view returns the checking of the
/// item it was made from, changing at most the <see cref="Path"/>
/// (<c>origin.Checking with { Path = new AccessPath.Streamed() }</c>).
/// </summary>
public sealed record ItemChecking
{
  internal ItemChecking(ICheckedItem? declared, AccessPath path)
  {
    Declared = declared;
    Path = path;
  }

  /// <summary>The declaring item's checks and observations; <c>null</c> when it declares none.</summary>
  internal ICheckedItem? Declared { get; init; }

  /// <summary>How this use touches the stored data.</summary>
  public AccessPath Path { get; init; }

  /// <summary>No declared checks, used whole.</summary>
  public static ItemChecking None { get; } = new(null, new AccessPath.InMemory());
}

/// <summary>
/// The single resolver of how checks are honored:
/// <c>Honoring = f(check kind, timing, access path, staged)</c>. Timings are
/// the Catalog Developer's promise and never change here; the resolver only
/// says how a timing is carried out, or that it can't be.
/// </summary>
public static class CheckHonoring
{
  /// <summary>
  /// How a check of <paramref name="kind"/> at <paramref name="timing"/> is
  /// carried out on <paramref name="path"/>.
  /// </summary>
  /// <param name="kind">What the check judges.</param>
  /// <param name="timing">One timing (a single flag).</param>
  /// <param name="path">How the use touches the stored data.</param>
  /// <param name="staged">
  /// For a read, whether every output of the reading step stages its write;
  /// for a write, whether the item's binding stages it (for an in-place
  /// write, the engine's write).
  /// </param>
  public static Honoring Resolve(CheckKind kind, CheckAt timing, AccessPath path, bool staged)
  {
    ArgumentNullException.ThrowIfNull(path);
    // Pre-flight and on-demand checks read what is stored, whatever the view.
    if (timing is CheckAt.PreFlightSample or CheckAt.PreFlightFull or CheckAt.OnDemand)
      return new Honoring.SeparateRead();
    return path switch
    {
      AccessPath.InMemory => timing == CheckAt.AfterWrite && staged
        ? new Honoring.Staged()
        : new Honoring.Inline(),
      AccessPath.Streamed => Streamed(kind, timing, staged),
      AccessPath.InPlace => InPlace(timing, staged),
    };
  }

  private static Honoring Streamed(CheckKind kind, CheckAt timing, bool staged) =>
    timing switch
    {
      CheckAt.AfterWrite => new Honoring.SeparateRead(),
      _ when kind != CheckKind.Dataset => new Honoring.Inline(),
      _ when staged => new Honoring.Staged(),
      CheckAt.BeforeRead => new Honoring.Unsupported(
        "a dataset check on a streamed read gives its verdict only after the step has seen "
          + "every row; it needs every output of the reading step to stage its write, so a "
          + "failed verdict can discard them"
      ),
      _ => new Honoring.Unsupported(
        "a dataset check on a streamed write gives its verdict only after every row is "
          + "written; it needs the item's binding to stage the write (.Staged())"
      ),
    };

  private static Honoring InPlace(CheckAt timing, bool staged) =>
    timing switch
    {
      CheckAt.BeforeRead or CheckAt.AfterWrite => new Honoring.SeparateRead(),
      CheckAt.BeforeWrite when staged => new Honoring.Staged(),
      _ => new Honoring.Unsupported(
        "an engine writing in place gives no rows to judge before the write; it needs the "
          + "item's binding to stage the engine's write (a staged bulk import, or a staged "
          + "location for its bytes)"
      ),
    };
}

/// <summary>
/// Whether the step running now stages every output it writes: what a
/// streamed read needs before it can judge dataset checks at
/// <see cref="CheckAt.BeforeRead"/>. The scheduler sets it around each step.
/// </summary>
internal static class ReadingStep
{
  private static readonly AsyncLocal<bool?> Ambient = new();

  /// <summary>
  /// <c>true</c> when the running step's outputs all stage their writes;
  /// <c>false</c> outside a step, so a read the scheduler didn't start
  /// judges conservatively.
  /// </summary>
  public static bool OutputsStaged => Ambient.Value ?? false;

  /// <summary>
  /// <c>true</c> when every one of <paramref name="outputs"/> stages its
  /// write: its binding's capabilities can hold the write unpublished until
  /// the step's checks settle.
  /// </summary>
  public static bool AllStaged(IEnumerable<IItem> outputs) =>
    outputs.All(o => o is IStagesWrites { StagesWrites: true });

  /// <summary>Run the code inside the returned scope as a step whose outputs are <paramref name="staged"/>.</summary>
  public static IDisposable Use(bool staged)
  {
    var previous = Ambient.Value;
    Ambient.Value = staged;
    return new Scope(previous);
  }

  private sealed class Scope(bool? previous) : IDisposable
  {
    public void Dispose() => Ambient.Value = previous;
  }
}

/// <summary>
/// A step output that can say whether its write stages: Core holds the
/// write unpublished until the checks settle, then publishes or discards it.
/// Read from the binding's capability evidence, never from a trait.
/// </summary>
internal interface IStagesWrites
{
  /// <summary><c>true</c> when the write this output receives stages.</summary>
  bool StagesWrites { get; }
}
