using Flowthru.Data.Catalog;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The pre-flight errors for the items a run's flows couldn't bind: one
/// <see cref="PreFlightError.RootUnbound"/> per root nothing binds, naming
/// every item on it, and one <see cref="PreFlightError.BindingFailed"/> per
/// other item.
/// </summary>
internal static class BindingFailurePreFlight
{
  public static IEnumerable<PreFlightError> Errors(IEnumerable<ItemBindingException> failures)
  {
    var roots = new List<(LocalRoot Root, List<string> Items)>();
    var others = new List<PreFlightError>();
    foreach (var failure in failures)
    {
      if (failure.InnerException is UnboundRootException unbound)
      {
        var index = roots.FindIndex(r => r.Root.Equals(unbound.Root));
        if (index < 0)
          roots.Add((unbound.Root, [failure.ItemLabel]));
        else if (!roots[index].Items.Contains(failure.ItemLabel, StringComparer.Ordinal))
          roots[index].Items.Add(failure.ItemLabel);
        continue;
      }
      others.Add(new PreFlightError.BindingFailed(failure.ItemLabel, failure.Message));
    }
    return roots
      .Select(r => (PreFlightError)new PreFlightError.RootUnbound(r.Root.Name, r.Items))
      .Concat(others);
  }
}
