using Flowthru.Data.Catalog;

namespace Flowthru.Validation.PreFlight.EFCore;

/// <summary>
/// The EF Core extension's pre-flight failures, reported under Core's
/// <see cref="PreFlightError.External"/> with their own <c>FTEF</c> codes.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item>FTEF3001: the item's provider can't run its bulk save. Found when the item binds, with no I/O.</item>
///   <item>FTEF3002: the item's database server can't run its bulk save's <c>MERGE</c>. Found by the database's pre-flight resource check.</item>
///   <item>FTEF3003: the item's <c>EFCoreTable()</c> or <c>EFCoreQuery()</c> bindings declare a different bulk save in different environments. Found by evaluating every environment's binding, with no I/O.</item>
/// </list>
/// </remarks>
public abstract record EFCorePreFlightError : IExtensionPreFlightError
{
  private EFCorePreFlightError() { }

  /// <inheritdoc/>
  public abstract string Message { get; }

  /// <inheritdoc/>
  public string Category => "efcore";

  /// <inheritdoc/>
  public abstract string DiagnosticCode { get; }

  /// <summary>
  /// The item's EF Core provider can't run the bulk save its binding
  /// declares: the provider isn't relational, isn't one bulk saves support,
  /// or has no <c>MERGE</c> for a save that matches rows.
  /// </summary>
  /// <param name="ItemLabel">The item whose binding declares the save.</param>
  /// <param name="Save">The bulk save.</param>
  /// <param name="Provider">The EF Core provider the item's context uses.</param>
  /// <param name="Reason">Why, and what to use instead.</param>
  public sealed record BulkSaveUnsupported(
    string ItemLabel,
    BulkSave Save,
    string Provider,
    string Reason
  ) : EFCorePreFlightError
  {
    /// <inheritdoc/>
    public override string Message =>
      $"Item '{ItemLabel}' declares BulkSave.{Save}, which {Provider} can't run: {Reason}";

    /// <inheritdoc/>
    public override string DiagnosticCode => "FTEF3001";
  }

  /// <summary>
  /// The database server is too old for the <c>MERGE</c> the bulk save
  /// runs: PostgreSQL before 15 has no <c>MERGE</c>, and before 17 no
  /// <c>WHEN NOT MATCHED BY SOURCE</c>.
  /// </summary>
  /// <param name="Context">The EF Core context type.</param>
  /// <param name="Save">The bulk save.</param>
  /// <param name="Server">The server and the version it reported.</param>
  /// <param name="Required">The oldest server that runs the save.</param>
  public sealed record BulkSaveServerTooOld(
    string Context,
    BulkSave Save,
    string Server,
    string Required
  ) : EFCorePreFlightError
  {
    /// <inheritdoc/>
    public override string Message =>
      $"{Context}'s database is {Server}, which can't run BulkSave.{Save}: it needs {Required}. "
      + (
        Save == BulkSave.InsertOrUpdateOrDelete
          ? "Upgrade the server, or use BulkSave.TruncateAndInsert, which leaves the table "
            + "holding the same rows."
          : "Upgrade the server, or write the upsert with .WithSave(…, WriteMode.Merge)."
      );

    /// <inheritdoc/>
    public override string DiagnosticCode => "FTEF3002";
  }

  /// <summary>
  /// The item's bindings that can declare a bulk save don't declare the same
  /// one in every environment, so how it writes, and the resource checks its
  /// database gets, would change with the environment. Every environment
  /// whose binding is an <c>EFCoreTable()</c> or <c>EFCoreQuery()</c> counts;
  /// one whose binding can't declare a bulk save (<c>NpgsqlTable()</c>, a
  /// file, memory) doesn't.
  /// </summary>
  /// <param name="ItemLabel">The item whose bindings disagree.</param>
  /// <param name="Saves">
  /// Each environment that counts, and the bulk save it declares
  /// (<c>null</c> for none), in the order the environment type declares them.
  /// </param>
  public sealed record BulkSaveVariesByEnvironment(
    string ItemLabel,
    IReadOnlyList<KeyValuePair<string, BulkSave?>> Saves
  ) : EFCorePreFlightError
  {
    /// <inheritdoc/>
    public override string Message =>
      $"Item '{ItemLabel}' declares a different bulk save in each environment ("
      + string.Join(", ", Saves.Select(s => $"{s.Key}: {Describe(s.Value)}"))
      + "), so how it writes and the checks its database gets would change with the "
      + "environment. Declare the same .WithBulkSave(…) on its EFCoreTable() or EFCoreQuery() "
      + "binding in every environment that has one, or none in any.";

    /// <inheritdoc/>
    public override string DiagnosticCode => "FTEF3003";

    private static string Describe(BulkSave? save) => save is { } s ? $"BulkSave.{s}" : "none";
  }
}
