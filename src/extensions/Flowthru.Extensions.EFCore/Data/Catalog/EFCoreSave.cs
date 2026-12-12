using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A custom write for an EF Core binding together with what it does to the
/// rows already stored, so <c>.WithSave(save)</c> reports the right write
/// mode without a second argument: a save built in a helper class can say
/// it appends or merges where it is defined. A bulk save is declared with
/// <c>.WithBulkSave(…)</c> instead, which reports its mode the same way.
/// </summary>
/// <param name="Write">The write: the context, the item's value, and a cancellation token.</param>
/// <param name="Mode">
/// What <paramref name="Write"/> does to the rows already stored:
/// <see cref="WriteMode.Overwrite"/> replaces them, <see cref="WriteMode.Append"/>
/// keeps them and adds the new rows, <see cref="WriteMode.Merge"/> upserts.
/// A write that appends or merges stores something other than what the step
/// returned, so the item's <c>Auto</c> checks also run after it.
/// </param>
/// <typeparam name="TContext">The EF Core context the write runs on.</typeparam>
/// <typeparam name="T">The item's value: <c>IEnumerable&lt;TRow&gt;</c> for a table, the entity for <c>EFCoreEntity()</c>.</typeparam>
public sealed record EFCoreSave<TContext, T>(
  Func<TContext, T, CancellationToken, Task> Write,
  WriteMode Mode
)
  where TContext : DbContext
{
  /// <summary>The write.</summary>
  public Func<TContext, T, CancellationToken, Task> Write { get; } =
    Write ?? throw new ArgumentNullException(nameof(Write));
}
