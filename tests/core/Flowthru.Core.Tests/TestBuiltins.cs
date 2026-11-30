using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;

namespace Flowthru.Core.Tests;

/// <summary>
/// Built-in checks are opt-in, and a catalog-free item (<c>new Item&lt;T&gt;</c>,
/// <c>ItemFactory</c>) has no anchor to declare them on. Tests of the probes
/// declare them here instead.
/// </summary>
internal static class TestBuiltins
{
  /// <summary>The read-side built-ins: exists, conforms to the schema, every row deserializes.</summary>
  internal static readonly string[] ReadSide =
  [
    BuiltinChecks.ShouldExist,
    BuiltinChecks.ShouldConformToSchema,
    BuiltinChecks.EveryRowShouldDeserialize,
  ];

  /// <summary>
  /// <paramref name="item"/> declaring the built-ins <paramref name="labels"/>
  /// names at their Auto timings; the read-side ones when none are named.
  /// </summary>
  internal static IItem<T> Declaring<T>(this IItem<T> item, params string[] labels)
  {
    var source = (Item<T>)item;
    var builtins = BuiltinCheckSet.Empty;
    foreach (var label in labels.Length > 0 ? labels : ReadSide)
      builtins = builtins.Add(new BuiltinCheck(label, CheckAt.Auto));
    return new Item<T>(
      source.Label,
      source.Storage,
      source.Checks,
      logger: null,
      source.ResourceChecks,
      source.BindingDependencies,
      source.BindingTraits,
      source.Constraints,
      source.StructuralChecks,
      source.Observations,
      builtins
    );
  }
}
