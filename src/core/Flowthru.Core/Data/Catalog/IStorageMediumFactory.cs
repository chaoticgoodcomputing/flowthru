using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Builds the live <see cref="IStorageMedium"/> for one kind of
/// <see cref="Medium{TSelf}"/> description. A medium package registers one
/// in the host's services (its <c>UseXxx()</c> call), holding whatever the
/// live medium needs (a client, credentials, options), and its medium's
/// <see cref="Medium{TSelf}.CreateMedium"/> resolves it by the medium's type.
/// </summary>
/// <typeparam name="TMedium">The medium description it builds for.</typeparam>
public interface IStorageMediumFactory<in TMedium>
  where TMedium : Medium<TMedium>
{
  /// <summary>
  /// The live medium for the resolved description <paramref name="medium"/>.
  /// Performs no I/O.
  /// </summary>
  IStorageMedium Create(TMedium medium);
}
