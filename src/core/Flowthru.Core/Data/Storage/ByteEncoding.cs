namespace Flowthru.Data.Storage;

/// <summary>
/// How an item's bytes are encoded, for an engine that reads or writes them
/// natively where they live. <see cref="ByteLocation"/> says <em>where</em>
/// the bytes are; this says <em>what</em> they are. Closed sum: one of the
/// well-known encodings an engine can read itself (<see cref="Parquet"/>,
/// <see cref="Csv"/>, <see cref="Json"/>), or <see cref="Opaque"/> for a
/// format no engine is expected to know.
/// </summary>
/// <remarks>
/// <para>
/// The hierarchy is closed via the private constructor — no derived case can
/// be added outside this file. Pattern-match exhaustively; new cases added
/// here will surface as compile diagnostics at every consumer until handled.
/// </para>
/// <para>
/// A binding's format half declares it (a file format's
/// <c>ByteEncoding</c>), so it's known as soon as the item binds, with no
/// I/O. An item's in-place view surfaces it
/// (<c>item.InPlace().ByteEncoding</c>), so an engine that reads only some
/// encodings can refuse an endpoint before it runs.
/// </para>
/// </remarks>
public abstract record ByteEncoding
{
  private ByteEncoding() { }

  /// <summary>
  /// The encoding's name as a person reads it in a diagnostic: <c>parquet</c>,
  /// <c>csv</c>, <c>json</c>, or an opaque format's own name.
  /// </summary>
  public abstract string Name { get; }

  /// <summary>Apache Parquet: a columnar file with its schema in its footer.</summary>
  public sealed record Parquet : ByteEncoding
  {
    /// <inheritdoc/>
    public override string Name => "parquet";
  }

  /// <summary>Delimited text: one row per line, under a header.</summary>
  public sealed record Csv : ByteEncoding
  {
    /// <inheritdoc/>
    public override string Name => "csv";
  }

  /// <summary>A JSON document: one value, or an array of rows.</summary>
  public sealed record Json : ByteEncoding
  {
    /// <inheritdoc/>
    public override string Name => "json";
  }

  /// <summary>
  /// A format with no well-known native encoding (a spreadsheet, XML, plain
  /// text, raw bytes): only its own format reads it.
  /// </summary>
  /// <param name="Format">The format's canonical name (<c>"excel"</c>), for diagnostics.</param>
  public sealed record Opaque(string Format) : ByteEncoding
  {
    /// <inheritdoc/>
    public override string Name => Format;
  }

  /// <summary>
  /// Terminal pattern match. Use this to consume a ByteEncoding at the
  /// boundary where you must collapse the sum into a single result type.
  /// </summary>
  public TResult Match<TResult>(
    Func<Parquet, TResult> onParquet,
    Func<Csv, TResult> onCsv,
    Func<Json, TResult> onJson,
    Func<Opaque, TResult> onOpaque
  ) =>
    this switch
    {
      Parquet parquet => onParquet(parquet),
      Csv csv => onCsv(csv),
      Json json => onJson(json),
      Opaque opaque => onOpaque(opaque),
      _ => throw new InvalidOperationException("Unreachable: ByteEncoding is a closed sum"),
    };
}
