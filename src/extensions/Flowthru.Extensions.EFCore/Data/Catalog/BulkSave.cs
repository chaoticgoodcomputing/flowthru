namespace Flowthru.Data.Catalog;

/// <summary>
/// How a bulk save (<c>.WithBulkSave(…)</c> on an <c>EFCoreTable()</c> or
/// <c>EFCoreQuery()</c> binding) writes the step's rows, by what it does to
/// the rows already in the table. Every bulk save runs in one transaction,
/// skips EF Core's change tracker, and loads the rows with the provider's
/// bulk path (binary <c>COPY</c> on PostgreSQL, <c>SqlBulkCopy</c> on SQL
/// Server, multi-row <c>INSERT</c> on SQLite).
/// </summary>
/// <remarks>
/// <para>
/// The two that match rows (<see cref="InsertOrUpdate"/>,
/// <see cref="InsertOrUpdateOrDelete"/>) match by the entity's primary key
/// and run as one SQL <c>MERGE</c> from a temporary table. Not every database
/// has it:
/// </para>
/// <list type="table">
///   <listheader><term>Provider</term><description>Supports</description></listheader>
///   <item><term>SQLite</term><description><see cref="Insert"/> and <see cref="TruncateAndInsert"/>; SQLite has no <c>MERGE</c>.</description></item>
///   <item><term>PostgreSQL</term><description>All four. <see cref="InsertOrUpdate"/> needs PostgreSQL 15, <see cref="InsertOrUpdateOrDelete"/> PostgreSQL 17.</description></item>
///   <item><term>SQL Server</term><description>All four.</description></item>
/// </list>
/// <para>
/// A bulk save the item's provider can't run fails pre-flight when the item
/// binds (FTEF3001), and one its server's version can't run fails the
/// pre-flight resource check on the database (FTEF3002), so neither is
/// found halfway through a write. An item bound per environment declares the
/// same bulk save on its <c>EFCoreTable()</c> or <c>EFCoreQuery()</c> binding
/// in every environment that has one, or none in any (FTEF3003).
/// </para>
/// </remarks>
public enum BulkSave
{
  /// <summary>
  /// Append the rows, leaving the stored rows alone. The binding reports
  /// <see cref="WriteMode.Append"/>.
  /// </summary>
  Insert,

  /// <summary>
  /// Empty the table, then insert the rows: a full replace. The binding
  /// reports <see cref="WriteMode.Overwrite"/>.
  /// </summary>
  TruncateAndInsert,

  /// <summary>
  /// Upsert by primary key: update the stored rows the input matches and
  /// insert the rest. The binding reports <see cref="WriteMode.Merge"/>.
  /// </summary>
  InsertOrUpdate,

  /// <summary>
  /// Sync by primary key: update the stored rows the input matches, insert
  /// the rest, and delete the stored rows the input doesn't have. The table
  /// then holds exactly the input, so the binding reports
  /// <see cref="WriteMode.Overwrite"/>.
  /// </summary>
  InsertOrUpdateOrDelete,
}

/// <summary>
/// Tuning for a bulk save (<c>.WithBulkSave(save, options)</c>) or a bulk
/// sink (<c>BulkSink.Insert</c>). Every setting has a default that suits
/// most writes.
/// </summary>
public sealed record BulkSaveOptions
{
  /// <summary>
  /// Rows sent per round trip. Defaults to 2000. A sink writes each batch it
  /// is given, at most this many rows, as one bulk copy.
  /// </summary>
  public int BatchSize { get; init; } = 2000;

  /// <summary>
  /// Seconds each bulk copy may take; <c>null</c> (the default) keeps the
  /// provider's own timeout, and <c>0</c> means no limit.
  /// </summary>
  public int? TimeoutSeconds { get; init; }

  /// <summary>
  /// Write the rows' own values into database-generated key columns instead
  /// of letting the database assign them. Defaults to <c>false</c>: a column
  /// the model marks as generated on add is left to the database. Applies to
  /// <see cref="BulkSave.Insert"/>, <see cref="BulkSave.TruncateAndInsert"/>
  /// and the sink; the matching saves always match on the rows' keys.
  /// </summary>
  public bool KeepIdentity { get; init; }
}
