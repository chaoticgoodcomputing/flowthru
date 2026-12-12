using System.Collections.Concurrent;
using System.Reflection;
using LinqToDB.Mapping;
using LinqToDB.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// The columns of an entity's owned types (<c>OwnsOne</c>, stored in the
/// owner's table), mapped for linq2db. linq2db's EF Core bridge maps an
/// entity's own properties only, so without these a bulk copy would leave
/// every owned column out. Each becomes a column of the owner whose member is
/// a path, <c>Features.Engines</c>, which linq2db reads through.
/// </summary>
/// <remarks>
/// What can't be flattened into the owner's table (an owned collection, an
/// owned type stored as JSON or in a table of its own, a complex property)
/// is refused when the item binds: <see cref="Unsupported"/>.
/// </remarks>
internal static class EFCoreBulkOwnedColumns
{
  private static readonly ConcurrentDictionary<(IModel, Type), MappingSchema?> Schemas = new();

  /// <summary>
  /// A mapping schema that adds <paramref name="entity"/>'s owned columns, or
  /// <c>null</c> when it owns none.
  /// </summary>
  internal static MappingSchema? SchemaFor(DbContext context, Type entity) =>
    Schemas.GetOrAdd((context.Model, entity), key => Build(key.Item1, key.Item2));

  /// <summary>
  /// The members of <paramref name="entity"/> a bulk copy can't write, or
  /// empty when it can write them all.
  /// </summary>
  internal static IReadOnlyList<string> Unsupported(DbContext context, Type entity)
  {
    if (context.Model.FindEntityType(entity) is not { } entityType)
      return [];
    var unsupported = new List<string>();
    Walk(entityType, prefix: "");
    return unsupported;

    void Walk(IEntityType type, string prefix)
    {
      foreach (var complex in type.GetComplexProperties())
        unsupported.Add($"{prefix}{complex.Name} (a complex property)");
      foreach (var navigation in type.GetNavigations())
      {
        var target = navigation.TargetEntityType;
        if (!target.IsOwned())
          continue;
        if (navigation.IsCollection)
          unsupported.Add($"{prefix}{navigation.Name} (an owned collection)");
        else if (target.IsMappedToJson())
          unsupported.Add($"{prefix}{navigation.Name} (an owned type stored as JSON)");
        else if (!SameTable(target, type))
          unsupported.Add($"{prefix}{navigation.Name} (an owned type in a table of its own)");
        else if (MayBeNull(navigation) && HasValueTypeColumns(target))
          unsupported.Add(
            $"{prefix}{navigation.Name} (an owned type that may be null and has non-nullable "
              + "value properties, which a null one would write as zeros; mark it non-nullable "
              + $"or configure .Navigation(e => e.{navigation.Name}).IsRequired())"
          );
        else
          Walk(target, $"{prefix}{navigation.Name}.");
      }
    }
  }

  // linq2db reads an owned column through its path, and a null owned value
  // reads as the column type's default: 0 for an int, where EF Core needs
  // NULL to read the owned value back as null.
  private static bool MayBeNull(INavigation navigation) =>
    !navigation.ForeignKey.IsRequiredDependent
    && (
      navigation.PropertyInfo is not { } property
      || new NullabilityInfoContext().Create(property).ReadState != NullabilityState.NotNull
    );

  private static bool HasValueTypeColumns(IEntityType owned) =>
    owned
      .GetProperties()
      .Any(p =>
        !p.IsShadowProperty()
        && !p.IsPrimaryKey()
        && p.ClrType.IsValueType
        && Nullable.GetUnderlyingType(p.ClrType) is null
      )
    || owned
      .GetNavigations()
      .Any(n =>
        n.TargetEntityType.IsOwned() && !n.IsCollection && HasValueTypeColumns(n.TargetEntityType)
      );

  private static bool SameTable(IEntityType owned, IEntityType owner) =>
    owned.GetTableName() == owner.GetTableName() && owned.GetSchema() == owner.GetSchema();

  private static MappingSchema? Build(IModel model, Type entity)
  {
    if (
      model.FindEntityType(entity) is not { } entityType
      || entityType.GetTableName() is not { } tableName
    )
      return null;
    var table = StoreObjectIdentifier.Table(tableName, entityType.GetSchema());
    var columns = new List<ColumnAttribute>();
    Collect(entityType, path: "");
    if (columns.Count == 0)
      return null;
    var schema = new MappingSchema();
    schema.AddMetadataReader(new Reader(entity, columns));
    return schema;

    void Collect(IEntityType type, string path)
    {
      foreach (var navigation in type.GetNavigations())
      {
        var owned = navigation.TargetEntityType;
        if (
          !owned.IsOwned()
          || navigation.IsCollection
          || owned.IsMappedToJson()
          || !SameTable(owned, entityType)
          || navigation.PropertyInfo is null
        )
          continue;
        var member = $"{path}{navigation.Name}";
        foreach (var property in owned.GetProperties())
        {
          // The owned type's key is the owner's key, already mapped.
          if (property.IsShadowProperty() || property.IsPrimaryKey())
            continue;
          if (property.GetColumnName(table) is not { } column)
            continue;
          columns.Add(
            new ColumnAttribute(column, $"{member}.{property.Name}")
            {
              CanBeNull = property.IsNullable,
              DbType = property.GetColumnType(table),
            }
          );
        }
        Collect(owned, $"{member}.");
      }
    }
  }

  private sealed class Reader(Type entity, IReadOnlyList<ColumnAttribute> columns) : IMetadataReader
  {
    private readonly string _id = $".{nameof(EFCoreBulkOwnedColumns)}.{Guid.NewGuid():N}.";

    public MappingAttribute[] GetAttributes(Type type) => type == entity ? [.. columns] : [];

    public MappingAttribute[] GetAttributes(Type type, MemberInfo memberInfo) => [];

    public MemberInfo[] GetDynamicColumns(Type type) => [];

    public string GetObjectID() => _id;
  }
}
