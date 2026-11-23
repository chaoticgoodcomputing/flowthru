using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Sheets;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Google Sheets binding description: a native table of
/// <typeparamref name="TRow"/> rows in a spreadsheet, addressed by
/// <c>(spreadsheet id, table name)</c>. Built with
/// <c>.Bind(b =&gt; b.Using&lt;ISheetsGateway&gt;().GoogleSheets(id, table))</c>;
/// inspecting it performs no I/O and resolves no services.
/// </summary>
/// <remarks>
/// <para>
/// The <see cref="ISheetsGateway"/> registered with
/// <c>builder.AddGoogleSheets(…)</c> is resolved when the item binds. It owns
/// authentication; the description never sees a credential.
/// </para>
/// <para>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>:
/// <c>SpreadsheetId</c> and <c>TableName</c>, so a staging spreadsheet can
/// replace the production one without a rebuild.
/// </para>
/// </remarks>
/// <typeparam name="TRow">The row type; flat, one property per column.</typeparam>
public sealed record GoogleSheetsBinding<TRow> : IBinding<IEnumerable<TRow>>
  where TRow : notnull, IFlatSchema
{
  /// <summary>Configuration key of <see cref="SpreadsheetId"/>.</summary>
  public const string SpreadsheetIdKey = "SpreadsheetId";

  /// <summary>Configuration key of <see cref="TableName"/>.</summary>
  public const string TableNameKey = "TableName";

  internal GoogleSheetsBinding(string spreadsheetId, string tableName)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(spreadsheetId);
    ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
    SpreadsheetId = spreadsheetId;
    TableName = tableName;
  }

  /// <inheritdoc/>
  public string Format => "google-sheets";

  /// <summary>The spreadsheet the table lives in.</summary>
  public string SpreadsheetId { get; private init; }

  /// <summary>
  /// The native table name, the item's identity in the spreadsheet. Flowthru
  /// creates the table on first write if it is absent.
  /// </summary>
  public string TableName { get; private init; }

  /// <summary>
  /// The write that replaces the default create-if-absent and atomic replace;
  /// <c>null</c> keeps the default.
  /// </summary>
  public Func<
    ISheetsGateway,
    string,
    string,
    IReadOnlyList<TRow>,
    CancellationToken,
    Task
  >? SaveFunc { get; private init; }

  /// <inheritdoc/>
  public IReadOnlyDictionary<string, string> Values =>
    new Dictionary<string, string>
    {
      [SpreadsheetIdKey] = SpreadsheetId,
      [TableNameKey] = TableName,
    };

  /// <summary>The gateway the adapter resolves from DI.</summary>
  public IReadOnlyList<ServiceDependency> ServiceDependencies =>
    [ServiceDependency.Of<ISheetsGateway>()];

  /// <summary>
  /// Replace the default write with <paramref name="saveFunc"/>, for an
  /// append or upsert recipe. It receives the gateway, spreadsheet id, table
  /// name, rows and cancellation token; compose on
  /// <see cref="GoogleSheetsStorageAdapter{TRow}.DefaultSave"/>.
  /// </summary>
  public GoogleSheetsBinding<TRow> WithSave(
    Func<ISheetsGateway, string, string, IReadOnlyList<TRow>, CancellationToken, Task> saveFunc
  )
  {
    ArgumentNullException.ThrowIfNull(saveFunc);
    return this with { SaveFunc = saveFunc };
  }

  /// <inheritdoc/>
  public IBinding<IEnumerable<TRow>> WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    return this with
    {
      SpreadsheetId = NonBlank(values, SpreadsheetIdKey) ?? SpreadsheetId,
      TableName = NonBlank(values, TableNameKey) ?? TableName,
    };
  }

  /// <inheritdoc/>
  public IStorageAdapter<IEnumerable<TRow>> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    return new GoogleSheetsStorageAdapter<TRow>(
      SpreadsheetId,
      TableName,
      ResolveGateway(context),
      SaveFunc
    );
  }

  private static string? NonBlank(IReadOnlyDictionary<string, string> values, string key)
  {
    if (!values.TryGetValue(key, out var value))
      return null;
    return string.IsNullOrWhiteSpace(value)
      ? throw new InvalidOperationException($"Google Sheets option '{key}' is blank.")
      : value;
  }

  private static ISheetsGateway ResolveGateway(BindingContext context)
  {
    var item = context.ItemLabel is { } label ? $"Item '{label}'" : "A Google Sheets item";
    if (context.Services is null)
    {
      throw new InvalidOperationException(
        $"{item} needs the host's services to resolve ISheetsGateway. Declare it in a "
          + "catalog registered with RegisterCatalog<TCatalog>()."
      );
    }
    return context.Services.GetService<ISheetsGateway>()
      ?? throw new InvalidOperationException(
        $"{item} reads through ISheetsGateway, but none is registered. Register one with "
          + "builder.AddGoogleSheets(…)."
      );
  }
}
