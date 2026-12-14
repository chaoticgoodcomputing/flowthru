using Flowthru.Data.Catalog;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.PreFlight.EFCore;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// The bulk save an <c>EFCoreTable()</c> or <c>EFCoreQuery()</c> binding
/// declares, which every environment's binding of an item that can declare
/// one must share: it decides how the item writes and which resource checks
/// its database gets. Only those bindings report it, so a binding that can't
/// declare a bulk save has no opinion. Only the mode counts:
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
