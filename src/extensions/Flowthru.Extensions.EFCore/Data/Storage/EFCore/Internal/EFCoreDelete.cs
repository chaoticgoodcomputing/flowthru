using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// The delete behind an EF Core item declared <c>.Transient()</c>: removes
/// the entity's rows with one <c>DELETE</c> (<c>ExecuteDelete</c>) and leaves
/// the table. The entity's global query filters apply, so rows they hide
/// survive, as they survive a save. A query that filters the table
/// (<c>WithQuery</c>) can't delete: it would remove rows it doesn't show.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal sealed class EFCoreDelete<TEntity>(Func<DbContext> createContext, bool canDelete)
  : ISupportsDelete
  where TEntity : class
{
  /// <inheritdoc/>
  public bool CanDelete => canDelete;

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Delete() =>
    canDelete
      ? FlowIO.LiftAsync(
        async ct =>
        {
          await using var context = createContext();
          var rows = context.Set<TEntity>();
          if (context.Database.IsRelational())
          {
            await rows.ExecuteDeleteAsync(ct).ConfigureAwait(false);
          }
          else
          {
            // A provider without SQL (InMemory) deletes through the change tracker.
            rows.RemoveRange(await rows.ToListAsync(ct).ConfigureAwait(false));
            await context.SaveChangesAsync(ct).ConfigureAwait(false);
          }
          return FlowUnit.Default;
        },
        source: $"EFCoreDelete[{typeof(TEntity).Name}]"
      )
      : FlowIO.Fail<FlowUnit>(
        new RuntimeError.External(
          $"EFCoreDelete[{typeof(TEntity).Name}]",
          new InvalidOperationException(
            $"Can't delete the rows of '{typeof(TEntity).Name}': {FilteredQuery.ReadOnlyReason}."
          )
        )
      );
}
