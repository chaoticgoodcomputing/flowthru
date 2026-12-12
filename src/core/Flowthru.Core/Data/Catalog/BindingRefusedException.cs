using Flowthru.Validation.PreFlight;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Thrown from <see cref="IBinding{T}.CreateAdapter"/> when a binding can't
/// do what it was declared to do in the selected environment, and its
/// extension has a pre-flight error that says why: an EF Core bulk save
/// on a provider that has no <c>MERGE</c>, for example. Pre-flight reports
/// <see cref="Error"/> under the extension's own diagnostic code
/// (<see cref="PreFlightError.External"/>) instead of the generic
/// <c>BindingFailed</c>, before any step runs and at every depth.
/// </summary>
/// <remarks>
/// Its message is <see cref="Error"/>'s, so the error should name the item.
/// Read outside a host, the item throws it like any other binding failure.
/// </remarks>
public sealed class BindingRefusedException : InvalidOperationException
{
  /// <summary>Refuse the binding with <paramref name="error"/>.</summary>
  public BindingRefusedException(IExtensionPreFlightError error)
    : base((error ?? throw new ArgumentNullException(nameof(error))).Message)
  {
    Error = error;
  }

  /// <summary>Why the binding can't be built, in its extension's terms.</summary>
  public IExtensionPreFlightError Error { get; }
}
