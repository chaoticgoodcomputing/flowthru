using Flowthru.Data.Catalog;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.PreFlight.EFCore;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// The bulk save an EF Core binding declares, which every environment's EF
/// Core binding of an item must share: it decides how the item writes and
/// which resource checks its database gets. Only the mode counts:
/// <see cref="BulkSaveOptions"/> tunes the write and may differ.
/// </summary>
/// <param name="Save">The bulk save; <c>null</c> for none.</param>
internal sealed record BulkSaveInvariant(BulkSave? Save) : EnvironmentInvariant
{
  /// <inheritdoc/>
  public override IExtensionPreFlightError Varies(
    string itemLabel,
    IReadOnlyList<EnvironmentInvariantArm> arms
  ) =>
    new EFCorePreFlightError.BulkSaveVariesByEnvironment(
      itemLabel,
      arms.Select(a => new KeyValuePair<string, BulkSave?>(
          a.Environment,
          ((BulkSaveInvariant)a.Invariant).Save
        ))
        .ToList()
    );
}
