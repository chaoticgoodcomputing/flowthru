using Flowthru.Data.Catalog;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The hermetic pre-flight check that an item's binding keeps its
/// <see cref="EnvironmentInvariant"/>s in every environment. It evaluates
/// every environment's arm of each declared item, not only the selected
/// environment's: arms are descriptions, so this builds no adapter and
/// resolves no service, and an arm whose services the host doesn't register
/// is still judged.
/// </summary>
/// <remarks>
/// Every item of each registered catalog counts, used by a flow or not.
/// Among an item's arms, those reporting an invariant of one type must report
/// equal ones; arms reporting none of that type don't take part. A binding
/// shared by every environment has one arm, so it never varies.
/// </remarks>
internal static class EnvironmentInvariantPreFlight
{
  /// <summary>
  /// One <see cref="PreFlightError.External"/> per item and kind of invariant
  /// its arms disagree on, with the error the invariant describes.
  /// </summary>
  public static IReadOnlyList<PreFlightError> Check(
    IServiceProvider services,
    IEnumerable<Type> catalogTypes
  )
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(catalogTypes);
    var catalogs = catalogTypes.Distinct().ToList();
    // Reading the declarations declares every item, which records its arms.
    _ = CatalogDeclarations.Read(services, catalogs);
    var errors = new List<PreFlightError>();
    foreach (var type in catalogs)
    {
      if (services.GetService(type) is not CatalogAbstract catalog)
        continue;
      foreach (var declared in catalog.DeclaredArms)
        errors.AddRange(Judge(declared.Label, declared.Arms()));
    }
    return errors;
  }

  /// <summary>
  /// The errors for <paramref name="arms"/> of the item
  /// <paramref name="label"/>: one per kind of invariant they disagree on.
  /// </summary>
  internal static IEnumerable<PreFlightError> Judge(string label, IReadOnlyList<BindingArm> arms)
  {
    var reported = arms.Where(a => a.Environment is not null)
      .SelectMany(a => a.Invariants.Select(i => new EnvironmentInvariantArm(a.Environment!, i)))
      .ToList();
    foreach (var kind in reported.GroupBy(r => r.Invariant.GetType()))
    {
      var each = kind.ToList();
      if (each.Select(r => r.Invariant).Distinct().Skip(1).Any())
        yield return new PreFlightError.External(each[0].Invariant.Varies(label, each));
    }
  }
}
