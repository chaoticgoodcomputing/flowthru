using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;

namespace Flowthru.Core.Tests;

/// <summary>
/// "Should exist" is on by default and the other built-in checks are opt-in.
/// Tests of the probes declare them on the item's anchor here.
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
  /// "Should exist" is the default, so naming it declares nothing.
  /// </summary>
  internal static ItemAnchor<T, SingleEnvironment> Declaring<T>(
    this ItemAnchor<T, SingleEnvironment> item,
    params string[] labels
  )
    where T : notnull
  {
    foreach (var label in labels.Length > 0 ? labels : ReadSide)
      item = label switch
      {
        BuiltinChecks.ShouldExist => item,
        BuiltinChecks.ShouldConformToSchema => item.CheckConformsToSchema(),
        BuiltinChecks.EveryRowShouldDeserialize => item.CheckEveryRowDeserializes(),
        BuiltinChecks.WriteTargetShouldBeReachable => item.CheckWriteTarget(),
        _ => throw new ArgumentException($"'{label}' isn't a built-in check.", nameof(labels)),
      };
    return item;
  }
}
