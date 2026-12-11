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
  /// Declared through the public <c>WithChecks(…)</c>, the path users take.
  /// </summary>
  internal static IItem<T> Declaring<T>(this IItem<T> item, params string[] labels)
    where T : notnull =>
    item.WithChecks(c =>
    {
      foreach (var label in labels.Length > 0 ? labels : ReadSide)
        c = label switch
        {
          BuiltinChecks.ShouldExist => c.CheckExists(),
          BuiltinChecks.ShouldConformToSchema => c.CheckConformsToSchema(),
          BuiltinChecks.EveryRowShouldDeserialize => c.CheckEveryRowDeserializes(),
          BuiltinChecks.WriteTargetShouldBeReachable => c.CheckWriteTarget(),
          _ => throw new ArgumentException($"'{label}' isn't a built-in check.", nameof(labels)),
        };
      return c;
    });
}
