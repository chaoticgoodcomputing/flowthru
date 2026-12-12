using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;

namespace Flowthru.Step.DuckDb;

/// <summary>
/// Binds one input catalog item to the SQL relation name a DuckDB
/// transform refers to it by. Build with <see cref="From{TRow}"/>; the
/// relation name defaults to the item's label, overridable when the
/// label doesn't read well in SQL (or collides with another input).
/// </summary>
/// <remarks>
/// <para>
/// The input is the item's in-place view (<c>item.InPlace()</c>), and its
/// declaration must opt into <c>.ByteAddressable()</c>: the engine reads the
/// item's bytes where they live. Construction fails immediately when the view
/// isn't byte-addressable, a wiring bug rather than a runtime condition;
/// Flowthru's analyzer reports it at design time. <em>Where</em> the bytes
/// live is resolved later, when the step executes, after the item's
/// <c>BeforeRead</c> checks judged what is stored.
/// </para>
/// <para>
/// Relation names are always quoted in the generated SQL, so any
/// non-empty name is legal here — but names that aren't plain
/// identifiers (<c>orders</c>, <c>raw_events</c>) must be
/// double-quoted in the transform SQL too, per standard SQL rules.
/// </para>
/// </remarks>
public sealed class DuckDbInputRelation
{
  private DuckDbInputRelation(
    IItem item,
    string relationName,
    FlowIO<ByteLocation> location,
    ByteEncoding encoding,
    Func<StepRun, FlowIO<FlowUnit>> checkBeforeRead,
    string rowSchemaName,
    Internal.DuckDbSchemaProjection declaredSchema
  )
  {
    Item = item;
    CheckBeforeRead = checkBeforeRead;
    RelationName = relationName;
    Location = location;
    Encoding = encoding;
    RowSchemaName = rowSchemaName;
    DeclaredSchema = declaredSchema;
  }

  /// <summary>
  /// The in-place view of the item feeding this relation — the step's DAG
  /// input, labelled like the item.
  /// </summary>
  public IItem Item { get; }

  /// <summary>
  /// The separate read that honors the item's <c>BeforeRead</c> checks and
  /// refuses it when the run marks it invalid; run by the step, with its
  /// run, before the engine reads the bytes.
  /// </summary>
  internal Func<StepRun, FlowIO<FlowUnit>> CheckBeforeRead { get; }

  /// <summary>The name the transform SQL refers to this input by.</summary>
  public string RelationName { get; }

  /// <summary>
  /// Deferred resolution of where the item's bytes live; run by the
  /// step at execution time.
  /// </summary>
  internal FlowIO<ByteLocation> Location { get; }

  /// <summary>
  /// How the item's binding encodes its bytes; the transform refuses any
  /// encoding but Parquet.
  /// </summary>
  internal ByteEncoding Encoding { get; }

  /// <summary>The declared row record type's name, for diagnostics.</summary>
  internal string RowSchemaName { get; }

  /// <summary>
  /// The declared row schema projected into DuckDB-checkable columns —
  /// what the hermetic pre-flight check builds this relation's empty
  /// in-engine table from. Carries a problem instead of columns when the
  /// row type can't be modelled; pre-flight surfaces that as a typed
  /// error rather than this constructor throwing (the runtime transform
  /// never needs the projection — it binds views over the real files).
  /// </summary>
  internal Internal.DuckDbSchemaProjection DeclaredSchema { get; }

  /// <summary>
  /// Bind <paramref name="item"/> as a transform input relation named
  /// <paramref name="relationName"/> (defaults to the item's label).
  /// </summary>
  /// <typeparam name="TRow">The item's row type.</typeparam>
  /// <param name="item">
  /// The in-place view of a byte-addressable, row-sequence catalog item,
  /// such as a Parquet item declared <c>.ByteAddressable()</c>:
  /// <c>catalog.Events.InPlace()</c>.
  /// </param>
  /// <param name="relationName">
  /// Optional SQL relation name override; <c>null</c> uses the item's
  /// label.
  /// </param>
  /// <exception cref="InvalidOperationException">The view isn't byte-addressable.</exception>
  public static DuckDbInputRelation From<TRow>(
    [DemandsCapability(ItemCapability.ByteAddressable)] InPlaceView<IEnumerable<TRow>> item,
    string? relationName = null
  )
    where TRow : notnull
  {
    if (item is null)
      throw new ArgumentNullException(nameof(item));

    var name = relationName ?? item.Label;
    if (string.IsNullOrWhiteSpace(name))
    {
      throw new ArgumentException(
        "Relation name cannot be null or whitespace.",
        nameof(relationName)
      );
    }

    // LocateBytes() demands the capability eagerly (throwing for a view
    // that isn't byte-addressable) and defers the actual resolution until
    // the returned effect runs. The encoding is known now, since the item
    // is bound; pre-flight refuses one that isn't Parquet. The
    // declared-schema projection is captured here, where TRow is statically
    // known, so pre-flight can model the relation without reflection.
    return new DuckDbInputRelation(
      item,
      name,
      item.LocateBytes(),
      item.ByteEncoding,
      item.CheckBeforeRead,
      typeof(TRow).Name,
      Internal.DuckDbDeclaredSchema.Project<TRow>()
    );
  }
}
