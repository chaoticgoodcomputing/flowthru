using Flowthru.Data.Catalog;
using Flowthru.Step.DuckDb;

namespace Flowthru.Flow;

/// <summary>
/// <c>AddDuckDbTransform</c> extension methods on
/// <see cref="FlowBuilder"/> — wire a SQL transform between the in-place
/// views of ordinary Parquet catalog items, executed entirely inside the
/// embedded DuckDB engine.
/// </summary>
/// <remarks>
/// <para>
/// Use a DuckDB transform where the step must consume all of its input
/// before emitting output — global sorts, deduplication, aggregation,
/// joins — over data too large to hold comfortably in memory. The engine
/// reads and writes the items' bytes where they live, so each endpoint is
/// the item's in-place view (<c>item.InPlace()</c>), and each item's
/// declaration opts into <c>.ByteAddressable()</c>. Each input binds to a
/// SQL relation named after its item label (override per input via
/// <see cref="DuckDbInputRelation.From{TRow}"/>), and the query's result is
/// written straight to the output item:
/// </para>
/// <code>
/// flow.AddDuckDbTransform(
///   label: "sort_events",
///   input: catalog.Events.InPlace(),          // relation "Events"
///   output: catalog.SortedEvents.InPlace(),
///   sql: "SELECT * FROM Events ORDER BY Country, OccurredAt",
///   engine: engine);                          // IDuckDbEngine from UseDuckDb()
/// </code>
/// <para>
/// The endpoints' checks are honored in place: each input's
/// <c>BeforeRead</c> checks run on a separate read before the engine starts;
/// the output's checks at write judge a staged result before it's published
/// when the output's binding stages, and otherwise its <c>AfterWrite</c>
/// checks run on a separate read of the result.
/// </para>
/// <para>
/// Every endpoint must be stored as Parquet. <c>.ByteAddressable()</c> says
/// where an item's bytes are, not what they are, and items bind per
/// environment, so pre-flight checks each endpoint's encoding
/// (<c>item.InPlace().ByteEncoding</c>) in the selected environment and
/// refuses any other (FTDDB3004); a run that skipped pre-flight refuses it
/// before the engine touches anything.
/// </para>
/// <para>
/// The SQL is schema-validated in phases: at pre-flight the hermetic
/// check registered by <c>UseDuckDb()</c> binds it against empty
/// in-engine tables built from the declared input schemas and verifies
/// the result against the output item's declared schema (no real data
/// touched — failures name the step, relation binding, and offending
/// columns); at execution the same verification runs against the real
/// endpoints before anything is written. Endpoints may be local files
/// or <c>s3://</c> objects (the engine reads and writes both
/// natively). Wiring problems — an endpoint that isn't byte-addressable,
/// duplicate relation names — fail here, at wire-up (and the analyzer
/// reports a missing <c>.ByteAddressable()</c> at design time), and a unit test
/// can run the same check via
/// <c>flow.ValidateDuckDbTransforms()</c> or
/// <c>FUnitContext.Validate(step)</c>.
/// </para>
/// </remarks>
public static class DuckDbStepFactory
{
  /// <summary>
  /// Add a DuckDB transform with one input and one output. The input
  /// binds to a relation named after its item label.
  /// </summary>
  /// <typeparam name="TIn">Input row type — must match the input item's element type.</typeparam>
  /// <typeparam name="TOut">Output row type — the schema the SQL result is verified against.</typeparam>
  /// <param name="builder">Flow builder.</param>
  /// <param name="label">Unique step label within the flow.</param>
  /// <param name="input">
  /// The input item's in-place view — a byte-addressable Parquet item; its
  /// label is the SQL relation name.
  /// </param>
  /// <param name="output">The output item's in-place view, which the result is written to.</param>
  /// <param name="sql">The transform body — a single SQL query over the input relation.</param>
  /// <param name="engine">The DuckDB engine (registered by <c>UseDuckDb()</c>).</param>
  /// <param name="options">Optional output-write tuning (compression, row-group size).</param>
  public static FlowBuilder AddDuckDbTransform<TIn, TOut>(
    this FlowBuilder builder,
    string label,
    [DemandsCapability(ItemCapability.ByteAddressable)] InPlaceView<IEnumerable<TIn>> input,
    [DemandsCapability(ItemCapability.ByteAddressable)] InPlaceView<IEnumerable<TOut>> output,
    string sql,
    IDuckDbEngine engine,
    DuckDbTransformOptions? options = null
  )
    where TIn : notnull
    where TOut : notnull
  {
    if (input is null)
      throw new ArgumentNullException(nameof(input));

    return builder.AddDuckDbTransform(
      label,
      new[] { DuckDbInputRelation.From(input) },
      output,
      sql,
      engine,
      options
    );
  }

  /// <summary>
  /// Add a DuckDB transform over any number of input relations — the
  /// multi-input shape for joins and unions. Bind each input with
  /// <see cref="DuckDbInputRelation.From{TRow}"/>, naming it explicitly
  /// where the item label doesn't read well in SQL.
  /// </summary>
  /// <typeparam name="TOut">Output row type — the schema the SQL result is verified against.</typeparam>
  /// <param name="builder">Flow builder.</param>
  /// <param name="label">Unique step label within the flow.</param>
  /// <param name="inputs">The input relation bindings; names must be distinct.</param>
  /// <param name="output">The output item's in-place view, which the result is written to.</param>
  /// <param name="sql">The transform body — a single SQL query over the bound relations.</param>
  /// <param name="engine">The DuckDB engine (registered by <c>UseDuckDb()</c>).</param>
  /// <param name="options">Optional output-write tuning (compression, row-group size).</param>
  public static FlowBuilder AddDuckDbTransform<TOut>(
    this FlowBuilder builder,
    string label,
    IReadOnlyList<DuckDbInputRelation> inputs,
    [DemandsCapability(ItemCapability.ByteAddressable)] InPlaceView<IEnumerable<TOut>> output,
    string sql,
    IDuckDbEngine engine,
    DuckDbTransformOptions? options = null
  )
    where TOut : notnull
  {
    if (builder is null)
      throw new ArgumentNullException(nameof(builder));
    if (string.IsNullOrWhiteSpace(label))
      throw new ArgumentException("Label cannot be null or whitespace.", nameof(label));

    var step = new DuckDbTransformStep<TOut>(
      label: label,
      sql: sql,
      inputs: inputs,
      output: output,
      engine: engine,
      options: options
    );

    return builder.Add(step);
  }
}
