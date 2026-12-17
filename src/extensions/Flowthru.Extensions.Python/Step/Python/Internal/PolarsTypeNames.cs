using Apache.Arrow;
using Apache.Arrow.Types;

namespace Flowthru.Step.Python.Internal;

/// <summary>
/// Spells an Arrow type as a Polars column annotation for generated Python schemas.
/// </summary>
/// <remarks>
/// This reads the Arrow type, not the CLR type, so the Arrow marshalling rules
/// carry no Python library's names for it.
/// </remarks>
internal static class PolarsTypeNames
{
  /// <summary>
  /// The annotation for <paramref name="type"/>. <c>Tracked</c> is false when Pyrefly
  /// can't read the type in a schema class: such a column makes it stop checking every
  /// column of the table (seen with Pyrefly 1.5.3).
  /// </summary>
  public static (string Name, bool Tracked) For(IArrowType type) =>
    type switch
    {
      Int32Type => ("pl.Int32", true),
      Int64Type => ("pl.Int64", true),
      FloatType => ("pl.Float32", true),
      DoubleType => ("pl.Float64", true),
      BooleanType => ("pl.Boolean", true),
      StringType => ("pl.String", true),
      BinaryType => ("pl.Binary", true),
      TimestampType => ("pl.Datetime", true),
      DurationType => ("pl.Duration", true),
      // Polars reads the arrow.uuid extension as its 16-byte storage.
      GuidType => ("pl.Binary", true),
      Decimal128Type => ("pl.Decimal", false),
      ListType => ("pl.List", false),
      _ => ("pl.DataType", false),
    };
}
