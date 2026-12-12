using Flowthru.Data.Storage;
using Flowthru.Validation.PreFlight.DuckDb;

namespace Flowthru.Step.DuckDb.Internal;

/// <summary>
/// The engine reads every input with <c>read_parquet</c> and writes its
/// output with <c>COPY … (FORMAT PARQUET)</c>, so every endpoint must be
/// encoded as Parquet. Byte addressing is a medium capability and says
/// nothing about the format, so this checks what each endpoint's format half
/// declared (<c>InPlaceView.ByteEncoding</c>). It reads the bound items'
/// declarations only, no data, so it's hermetic.
/// </summary>
internal static class DuckDbEndpointEncodings
{
  /// <summary>An endpoint whose bytes aren't Parquet.</summary>
  public sealed record Refused(string Endpoint, string ItemLabel, ByteEncoding Encoding);

  /// <summary>Every endpoint of <paramref name="transform"/> whose bytes aren't Parquet, inputs first.</summary>
  public static IReadOnlyList<Refused> NotParquet(IDuckDbTransformDescriptor transform) =>
    transform
      .InputRelations.Select(r => new Refused(
        $"input relation '{r.RelationName}'",
        r.Item.Label,
        r.Encoding
      ))
      .Append(new Refused("output", transform.OutputItem.Label, transform.OutputEncoding))
      .Where(e => e.Encoding is not ByteEncoding.Parquet)
      .ToList();

  /// <summary>
  /// Every check the design-time and pre-flight surfaces run for one
  /// transform: the endpoints' encodings, then the SQL against the declared
  /// schemas. Both run, so every finding reports at once.
  /// </summary>
  public static async Task<IReadOnlyList<DuckDbPreFlightError>> CheckAsync(
    IDuckDbTransformDescriptor transform,
    CancellationToken cancellationToken
  )
  {
    var refused = NotParquet(transform)
      .Select(e =>
        (DuckDbPreFlightError)
          new DuckDbPreFlightError.EndpointNotParquet(
            transform.Label,
            e.Endpoint,
            e.ItemLabel,
            e.Encoding
          )
      );
    var sql = await DuckDbSqlSchemaCheck
      .RunAsync(transform, cancellationToken)
      .ConfigureAwait(false);
    return [.. refused, .. sql];
  }
}
