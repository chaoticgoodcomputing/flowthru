using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// Pre-flight validator that compares an EF Core entity's expected
/// column shape against the live database table.
/// </summary>
/// <remarks>
/// <para>
/// Connectivity probes (e.g. <c>DbSet.AnyAsync()</c>) confirm a table is
/// reachable but say nothing about whether its columns match what the
/// entity expects. A renamed or dropped column passes connectivity, then
/// fails mid-pipeline when a step actually tries to read or write —
/// wasting all preceding compute.
/// </para>
/// <para>
/// This validator closes that gap for three drift cases: missing columns
/// (declared on the entity but absent in the table), nullability
/// mismatches (entity expects NOT NULL but the column allows NULL — a
/// guaranteed runtime read failure on the first NULL row), and column-
/// type mismatches (e.g. entity property mapped to a Postgres native
/// enum but the column is <c>integer</c>, which only fails at INSERT
/// time as PG <c>42804: column type mismatch</c>).
/// </para>
/// <para>
/// Column-type comparison routes through EF Core's
/// <see cref="IRelationalTypeMappingSource"/>: each side's store-type
/// string is resolved to a canonical <see cref="RelationalTypeMapping"/>
/// and compared by canonical store type + CLR type. This delegates
/// every alias the provider knows about (Npgsql's <c>int</c> ↔
/// <c>integer</c> ↔ <c>int4</c>, SqlServer's <c>varchar(255)</c> ↔
/// <c>varchar</c>) to the provider, so we don't maintain a per-provider
/// alias table.
/// </para>
/// <para>
/// Facets (size, precision, scale) are compared from the schema table's
/// <c>ColumnSize</c>, <c>NumericPrecision</c> and <c>NumericScale</c>,
/// because its <c>DataTypeName</c> drops them (Npgsql reports
/// <c>varchar(64)</c> as <c>character varying</c>, issue #153). A provider
/// whose schema table carries none of those columns can't show facet drift,
/// so none is reported.
/// </para>
/// </remarks>
internal static class EFCoreShapeValidator
{
  /// <summary>
  /// Compare the EF Core model's expected columns for
  /// <paramref name="entityClrType"/> against the live table's columns.
  /// Returns a successful <see cref="ValidationResult"/> on agreement
  /// or a SchemaMismatch / InspectionFailure on drift.
  /// </summary>
  /// <remarks>
  /// A facet-only column-type mismatch (same base type, same CLR type,
  /// different facets: <c>numeric(18,6)</c> against <c>numeric</c>,
  /// <c>varchar(20)</c> against <c>varchar</c>) is reported as
  /// <see cref="ValidationErrorType.TypeMismatch"/>: reads and writes still
  /// succeed against such a column, so the EF Core bindings report it as a
  /// warning (<see cref="EFCoreChecks.Structural{T}"/>). Every other type
  /// mismatch (a different base type, which fails at INSERT or when a row is
  /// materialized) is <see cref="ValidationErrorType.SchemaMismatch"/>.
  /// </remarks>
  public static async Task<ValidationResult> ValidateAsync(
    DbContext context,
    Type entityClrType,
    string catalogKey,
    CancellationToken ct
  )
  {
    var efEntityType = context.Model.FindEntityType(entityClrType);
    if (efEntityType is null)
    {
      // Adapter constructors guard this; defensive skip rather than crash.
      return ValidationResult.Success();
    }

    var tableName = efEntityType.GetTableName();
    if (string.IsNullOrEmpty(tableName))
    {
      // Keyless / SQL-query-backed entities have no single table to inspect.
      return ValidationResult.Success();
    }
    var schema = efEntityType.GetSchema();
    var storeId = StoreObjectIdentifier.Table(tableName, schema);

    var expectedColumns = efEntityType
      .GetProperties()
      .Select(p => new ExpectedColumn(
        Name: p.GetColumnName(storeId) ?? p.Name,
        IsNullable: p.IsNullable,
        StoreType: p.GetColumnType(storeId)
      ))
      .ToList();

    Dictionary<string, ActualColumn> actualColumns;
    try
    {
      actualColumns = await ReadActualColumnsAsync(context, tableName, schema, ct);
    }
    catch (Exception ex)
    {
      return ValidationResult.Failure(
        catalogKey: catalogKey,
        errorType: ValidationErrorType.InspectionFailure,
        message: $"Failed to read column metadata for table '{FormatTableName(schema, tableName)}'",
        details: $"Via {context.GetType().Name} on {GetConnectionDescription(context)}: {ex.Message}"
      );
    }

    if (actualColumns.Count == 0)
    {
      return ValidationResult.Failure(
        catalogKey: catalogKey,
        errorType: ValidationErrorType.InspectionFailure,
        message: $"Could not retrieve column metadata for table '{FormatTableName(schema, tableName)}'",
        details: $"Via {context.GetType().Name} on {GetConnectionDescription(context)}: "
          + "the table is reachable but the provider returned no columns."
      );
    }

    var missing = expectedColumns
      .Where(e => !actualColumns.ContainsKey(e.Name))
      .Select(e => e.Name)
      .ToList();

    if (missing.Count > 0)
    {
      return ValidationResult.Failure(
        catalogKey: catalogKey,
        errorType: ValidationErrorType.SchemaMismatch,
        message: $"Table '{FormatTableName(schema, tableName)}' is missing column(s) expected by entity '{entityClrType.Name}': "
          + string.Join(", ", missing),
        details: $"Via {context.GetType().Name} on {GetConnectionDescription(context)}. "
          + $"Expected columns: [{string.Join(", ", expectedColumns.Select(c => c.Name))}]. "
          + $"Actual columns: [{string.Join(", ", actualColumns.Keys)}]."
      );
    }

    var nullabilityMismatches = expectedColumns
      .Where(e => !e.IsNullable && actualColumns[e.Name].IsNullable)
      .Select(e => e.Name)
      .ToList();

    if (nullabilityMismatches.Count > 0)
    {
      return ValidationResult.Failure(
        catalogKey: catalogKey,
        errorType: ValidationErrorType.SchemaMismatch,
        message: $"Table '{FormatTableName(schema, tableName)}' nullability mismatch with entity '{entityClrType.Name}': "
          + $"column(s) {string.Join(", ", nullabilityMismatches)} are NOT NULL on the entity but allow NULL in the database",
        details: $"Via {context.GetType().Name} on {GetConnectionDescription(context)}. "
          + "NULL values in these columns will cause runtime read failures when materializing the entity."
      );
    }

    var typeMappingSource = context.GetService<IRelationalTypeMappingSource>();
    var typeMismatches = new List<TypeMismatch>();
    foreach (var expected in expectedColumns)
    {
      var actual = actualColumns[expected.Name];
      if (string.IsNullOrEmpty(expected.StoreType) || string.IsNullOrEmpty(actual.DataTypeName))
      {
        continue;
      }

      var expectedMapping = typeMappingSource.FindMapping(expected.StoreType);
      var actualMapping = typeMappingSource.FindMapping(actual.DataTypeName);
      if (expectedMapping is null || actualMapping is null)
      {
        // Provider doesn't recognize one or both type strings — best-effort skip.
        continue;
      }

      if (
        !string.Equals(
          expectedMapping.StoreType,
          actualMapping.StoreType,
          StringComparison.OrdinalIgnoreCase
        )
        || expectedMapping.ClrType != actualMapping.ClrType
      )
      {
        var facetOnly = IsFacetOnly(expectedMapping, actualMapping);
        // The schema reader's DataTypeName drops facets (Npgsql reports
        // varchar(64) as "character varying"), so compare the facets it
        // reports separately (issue #153); a reader that reports none can't
        // show facet drift.
        if (facetOnly && (actual.Facets is null || actual.Facets.Matches(expectedMapping)))
        {
          continue;
        }
        typeMismatches.Add(
          new TypeMismatch(
            ColumnName: expected.Name,
            ExpectedStoreType: expected.StoreType,
            ExpectedCanonical: expectedMapping.StoreType,
            ExpectedClrType: expectedMapping.ClrType,
            ActualStoreType: actual.Facets?.Describe(actual.DataTypeName) ?? actual.DataTypeName,
            ActualCanonical: actualMapping.StoreType,
            ActualClrType: actualMapping.ClrType,
            FacetOnly: facetOnly
          )
        );
      }
    }

    if (typeMismatches.Count > 0)
    {
      var errors = typeMismatches
        .GroupBy(m => m.FacetOnly)
        .OrderBy(g => g.Key) // base-type drift (the blocking error) first
        .Select(g => new ValidationError(
          catalogKey: catalogKey,
          errorType: g.Key ? ValidationErrorType.TypeMismatch : ValidationErrorType.SchemaMismatch,
          message: $"Table '{FormatTableName(schema, tableName)}' column-type mismatch with entity '{entityClrType.Name}': "
            + string.Join("; ", g.Select(Summarize)),
          details: $"Via {context.GetType().Name} on {GetConnectionDescription(context)}. "
            + "EFCore's IProperty.GetColumnType() reports the provider-specific store type for the entity "
            + "property; the schema reader's DataTypeName reports what the database actually has."
        ));
      return new ValidationResult(errors);
    }

    return ValidationResult.Success();
  }

  /// <summary>
  /// True when <paramref name="shape"/> holds drift that stops a read probe
  /// before it reads rows: anything but facet-only column-type drift.
  /// </summary>
  public static bool BlocksReads(ValidationResult shape) =>
    shape.Errors.Any(e => e.ErrorType != ValidationErrorType.TypeMismatch);

  /// <summary>
  /// <paramref name="rows"/>, the row checks' result, with the facet-only
  /// drift <paramref name="shape"/> found ahead of them.
  /// </summary>
  public static ValidationResult WithFacetDrift(ValidationResult shape, ValidationResult rows) =>
    shape.IsValid ? rows : new ValidationResult([.. shape.Errors, .. rows.Errors]);

  /// <summary>
  /// Read the live column shape for <paramref name="tableName"/> via a
  /// zero-row probe (<c>SELECT * FROM ... WHERE 1 = 0</c>) and inspect
  /// the resulting reader's schema. Portable across every ADO.NET
  /// provider — relies only on universal SQL and
  /// <see cref="IDataReader.GetSchemaTable"/>, avoiding provider-specific
  /// gaps in <c>DbConnection.GetSchema</c> support.
  /// </summary>
  private static async Task<Dictionary<string, ActualColumn>> ReadActualColumnsAsync(
    DbContext context,
    string tableName,
    string? schema,
    CancellationToken ct
  )
  {
    var sqlGen = context.GetService<ISqlGenerationHelper>();
    var qualifiedTable = sqlGen.DelimitIdentifier(tableName, schema);

    var connection = context.Database.GetDbConnection();
    var openedHere = connection.State != ConnectionState.Open;
    try
    {
      if (openedHere)
      {
        await connection.OpenAsync(ct).ConfigureAwait(false);
      }

      await using var cmd = connection.CreateCommand();
      cmd.CommandText = $"SELECT * FROM {qualifiedTable} WHERE 1 = 0";
      cmd.CommandType = CommandType.Text;

      // KeyInfo is required for Npgsql to populate AllowDBNull from
      // pg_attribute.attnotnull. SQLite and SqlClient tolerate it
      // without behaviour change.
      await using var reader = await cmd.ExecuteReaderAsync(
          CommandBehavior.SchemaOnly | CommandBehavior.SingleResult | CommandBehavior.KeyInfo,
          ct
        )
        .ConfigureAwait(false);

      return BuildColumnDictionary(reader);
    }
    finally
    {
      if (openedHere && connection.State == ConnectionState.Open)
      {
        await connection.CloseAsync().ConfigureAwait(false);
      }
    }
  }

  private static Dictionary<string, ActualColumn> BuildColumnDictionary(DbDataReader reader)
  {
    var dict = new Dictionary<string, ActualColumn>(StringComparer.OrdinalIgnoreCase);

    var schemaTable = reader.GetSchemaTable();
    if (schemaTable is null)
    {
      // Provider couldn't materialise a schema. Fall back to FieldCount /
      // GetName: column presence only, nullability + type checks become no-ops.
      for (var i = 0; i < reader.FieldCount; i++)
      {
        var name = reader.GetName(i);
        if (!string.IsNullOrEmpty(name))
        {
          dict[name] = new ActualColumn(name, IsNullable: true, DataTypeName: null, Facets: null);
        }
      }
      return dict;
    }

    foreach (DataRow row in schemaTable.Rows)
    {
      var nameObj = row["ColumnName"];
      if (nameObj is null || nameObj == DBNull.Value)
        continue;
      var name = nameObj.ToString()!;
      var isNullable = ParseAllowDbNull(
        schemaTable.Columns.Contains("AllowDBNull") ? row["AllowDBNull"] : null
      );
      var dataTypeName = schemaTable.Columns.Contains("DataTypeName")
        ? row["DataTypeName"]?.ToString()
        : null;
      dict[name] = new ActualColumn(name, isNullable, dataTypeName, ReadFacets(schemaTable, row));
    }
    return dict;
  }

  /// <summary>
  /// The column's facets from the schema table's <c>ColumnSize</c>,
  /// <c>NumericPrecision</c> and <c>NumericScale</c>, or <c>null</c> when
  /// the provider's schema table carries none of them. A non-positive size
  /// or precision means the column has no such bound (Npgsql reports an
  /// unbounded <c>varchar</c> as size -1 and a bare <c>numeric</c> as
  /// precision 0), and so does one beyond <see cref="int"/>.
  /// </summary>
  internal static ColumnFacets? ReadFacets(DataTable schemaTable, DataRow row)
  {
    if (
      !schemaTable.Columns.Contains("ColumnSize")
      && !schemaTable.Columns.Contains("NumericPrecision")
    )
    {
      return null;
    }
    var size = Positive(schemaTable, row, "ColumnSize");
    var precision = Positive(schemaTable, row, "NumericPrecision");
    int? scale = precision is null ? null : Read(schemaTable, row, "NumericScale") ?? 0;
    return new ColumnFacets(size, precision, scale);

    static int? Positive(DataTable table, DataRow row, string column) =>
      Read(table, row, column) is int value && value > 0 ? value : null;

    // A bound beyond int (a provider reporting a long size for an unbounded
    // type) reads as unbounded rather than overflowing.
    static int? Read(DataTable table, DataRow row, string column) =>
      table.Columns.Contains(column)
      && row[column] is not DBNull and not null
      && Convert.ToInt64(row[column], System.Globalization.CultureInfo.InvariantCulture)
        is var value
          and >= int.MinValue
          and <= int.MaxValue
        ? (int)value
        : null;
  }

  private static bool ParseAllowDbNull(object? value)
  {
    // When AllowDBNull is unreadable, treat the column as NOT NULL so
    // the nullability check is a safe no-op. The opposite default
    // would reliably false-flag every non-nullable entity property.
    if (value is null || value == DBNull.Value)
      return false;
    if (value is bool b)
      return b;
    var str = value.ToString() ?? string.Empty;
    return str.Equals("YES", StringComparison.OrdinalIgnoreCase)
      || str.Equals("TRUE", StringComparison.OrdinalIgnoreCase)
      || str == "1";
  }

  private static string Summarize(TypeMismatch m) =>
    $"{m.ColumnName} (entity: {m.ExpectedStoreType} → {m.ExpectedClrType.Name}; "
    + $"database: {m.ActualStoreType} → {m.ActualClrType.Name})";

  /// <summary>
  /// True when the two mappings differ only in their facets (precision,
  /// scale, length) or in an alias of the same base type: the provider maps
  /// both through the same <see cref="RelationalTypeMapping"/> kind, to the
  /// same CLR and <see cref="DbType"/>. Such drift, e.g. <c>numeric(18,6)</c>
  /// against <c>numeric</c> or <c>varchar(20)</c> against
  /// <c>character varying</c>, still accepts writes, and schema readers often
  /// drop the facets anyway. A different base type (<c>integer</c> against
  /// <c>text</c>, a native enum against <c>integer</c>) maps through a
  /// different kind and isn't facet-only.
  /// </summary>
  /// <remarks>
  /// Compared by mapping kind rather than by store-type name because the
  /// provider keeps the name it was asked for (<c>varchar</c> and
  /// <c>character varying</c> both resolve, each under its own name).
  /// </remarks>
  private static bool IsFacetOnly(RelationalTypeMapping expected, RelationalTypeMapping actual) =>
    expected.GetType() == actual.GetType()
    && expected.ClrType == actual.ClrType
    && expected.DbType == actual.DbType;

  private static string FormatTableName(string? schema, string table) =>
    string.IsNullOrEmpty(schema) ? table : $"{schema}.{table}";

  private static string GetConnectionDescription(DbContext context)
  {
    try
    {
      var conn = context.Database.GetDbConnection();
      var dataSource = conn.DataSource;
      var database = conn.Database;
      return string.IsNullOrEmpty(dataSource) ? database : $"{dataSource}/{database}";
    }
    catch
    {
      return "(connection info unavailable)";
    }
  }

  private record ExpectedColumn(string Name, bool IsNullable, string? StoreType);

  private record ActualColumn(
    string Name,
    bool IsNullable,
    string? DataTypeName,
    ColumnFacets? Facets
  );

  /// <summary>A live column's size, precision and scale; <c>null</c> is unbounded.</summary>
  internal sealed record ColumnFacets(int? Size, int? Precision, int? Scale)
  {
    /// <summary>
    /// True when the model's mapping declares the same bounds. The scale is
    /// compared only under a precision (a bare <c>numeric</c> has neither).
    /// </summary>
    public bool Matches(RelationalTypeMapping expected) =>
      Size == expected.Size
      && Precision == expected.Precision
      && (Precision is null || Scale == (expected.Scale ?? 0));

    /// <summary><paramref name="dataTypeName"/> with these facets, as DDL spells them.</summary>
    public string Describe(string dataTypeName) =>
      (Size, Precision) switch
      {
        (not null, _) => $"{dataTypeName}({Size})",
        (null, not null) when Scale is > 0 => $"{dataTypeName}({Precision},{Scale})",
        (null, not null) => $"{dataTypeName}({Precision})",
        _ => dataTypeName,
      };
  }

  private record TypeMismatch(
    string ColumnName,
    string ExpectedStoreType,
    string ExpectedCanonical,
    Type ExpectedClrType,
    string ActualStoreType,
    string ActualCanonical,
    Type ActualClrType,
    bool FacetOnly
  );
}
