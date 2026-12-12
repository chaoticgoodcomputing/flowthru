using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Query;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// The pieces of <see cref="EFCoreQueryStorageAdapter{T}"/>'s fused
/// <c>DELETE</c> + <c>INSERT … SELECT</c> save that decide whether it is
/// safe: which columns the INSERT names, a SELECT that lists exactly those
/// columns in that order, and whether the query reads the destination table.
/// </summary>
internal static class FusedInsert
{
  private static readonly MethodInfo EfPropertyMethod = typeof(EF).GetMethod(nameof(EF.Property))!;

  /// <summary>
  /// The destination's mapped properties with their column names in
  /// <paramref name="table"/>, in the order the INSERT lists them.
  /// </summary>
  internal static IReadOnlyList<(IProperty Property, string Column)> Columns(
    IEntityType entityType,
    StoreObjectIdentifier table
  ) =>
    entityType
      .GetProperties()
      .Select(p => (Property: p, Column: p.GetColumnName(table)))
      .Where(c => c.Column is not null)
      .Select(c => (c.Property, c.Column!))
      .ToList();

  /// <summary>
  /// Project <paramref name="query"/> to one array element per property, in
  /// the order given. EF Core adds a projection's columns to the SELECT in
  /// the order it visits them, so the SELECT lists the columns in this order
  /// unless two elements translate to the same column (EF Core then selects
  /// it once); the caller compares the SELECT's column count to rule that
  /// out.
  /// </summary>
  internal static IQueryable<object?[]> SelectColumns<T>(
    IQueryable<T> query,
    IReadOnlyList<IProperty> properties
  )
  {
    var row = Expression.Parameter(typeof(T), "row");
    var values = properties.Select(p =>
      (Expression)Expression.Convert(ReadProperty(row, p), typeof(object))
    );
    var selector = Expression.Lambda<Func<T, object?[]>>(
      Expression.NewArrayInit(typeof(object), values),
      row
    );
    return query.Select(selector);
  }

  /// <summary>
  /// Filter <paramref name="query"/> to rows where any property is null.
  /// EF Core evaluates a final projection's untranslatable values on the
  /// client but must translate a filter to SQL, so translating this query
  /// throws <see cref="InvalidOperationException"/> when any property's
  /// value is client-computed. A null test translates for every column type
  /// (an ordering or a comparison doesn't: SQLite can't sort
  /// <c>DateTimeOffset</c>, <c>TimeSpan</c> or <c>ulong</c>). Only
  /// translated, never run.
  /// </summary>
  internal static IQueryable<T> WhereAnyIsNull<T>(
    IQueryable<T> query,
    IReadOnlyList<IProperty> properties
  )
  {
    var row = Expression.Parameter(typeof(T), "row");
    var tests = properties.Select(p =>
    {
      var value = ReadProperty(row, p);
      if (value.Type.IsValueType && Nullable.GetUnderlyingType(value.Type) is null)
        value = Expression.Convert(value, typeof(Nullable<>).MakeGenericType(value.Type));
      return (Expression)Expression.Equal(value, Expression.Constant(null, value.Type));
    });
    var predicate = Expression.Lambda<Func<T, bool>>(tests.Aggregate(Expression.OrElse), row);
    return query.Where(predicate);
  }

  /// <summary>
  /// <c>true</c> when <paramref name="expression"/> may read
  /// <paramref name="table"/>: it names an entity mapped to the table (as a
  /// query root, a <c>Set&lt;T&gt;()</c>/<c>DbSet</c> in a subquery, or a
  /// navigation), or it embeds SQL the model can't see into
  /// (<c>FromSql</c>, <c>SqlQuery</c>, table-valued functions).
  /// </summary>
  internal static bool ReadsTable(Expression expression, IModel model, StoreObjectIdentifier table)
  {
    var visitor = new TableReadVisitor(model, table);
    visitor.Visit(expression);
    return visitor.Found;
  }

  private static Expression ReadProperty(ParameterExpression row, IProperty property) =>
    property.PropertyInfo is { } info && info.DeclaringType!.IsAssignableFrom(row.Type)
      ? Expression.Property(row, info)
    : property.FieldInfo is { } field && field.DeclaringType!.IsAssignableFrom(row.Type)
      ? Expression.Field(row, field)
    : Expression.Call(
      EfPropertyMethod.MakeGenericMethod(property.ClrType),
      row,
      Expression.Constant(property.Name)
    );

  private sealed class TableReadVisitor(IModel model, StoreObjectIdentifier table)
    : ExpressionVisitor
  {
    public bool Found { get; private set; }

    public override Expression? Visit(Expression? node)
    {
      if (Found || node is null)
        return node;
      if (node is QueryRootExpression root)
      {
        // A plain entity root reads its entity's tables. Inline and parameter
        // roots read values from the query. Every other root (FromSql,
        // SqlQuery, a table-valued function, a provider's own) runs SQL the
        // model can't see into, so it might read the table.
        Found = root switch
        {
          InlineQueryRootExpression or ParameterQueryRootExpression => false,
          EntityQueryRootExpression entity
            when root.GetType() == typeof(EntityQueryRootExpression) => MapsTable(
            entity.EntityType
          ),
          _ => true,
        };
        return node;
      }
      return base.Visit(node);
    }

    protected override Expression VisitConstant(ConstantExpression node)
    {
      // A captured query (a DbSet, or an IQueryable built elsewhere): EF Core
      // inlines its expression, so read that.
      if (node.Value is IQueryable captured && captured.Expression != node)
        Visit(captured.Expression);
      return node;
    }

    protected override Expression VisitMember(MemberExpression node)
    {
      if (Navigation(node.Expression?.Type, node.Member.Name) is { } target && MapsTable(target))
      {
        Found = true;
        return node;
      }
      if (IsQueryable(node.Type))
      {
        // A DbSet property or a captured query variable: read its value
        // when it's reachable from constants, else judge it by element type.
        if (TryEvaluate(node, out var value) && value is IQueryable captured)
        {
          Visit(captured.Expression);
          return node;
        }
        if (QueriedEntity(node.Type) is { } queried && MapsTable(queried))
        {
          Found = true;
          return node;
        }
      }
      return base.VisitMember(node);
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
      if (
        node.Method is { Name: nameof(DbContext.Set), IsGenericMethod: true }
        && node.Method.GetParameters().Length == 0
        && typeof(DbContext).IsAssignableFrom(node.Method.DeclaringType)
        && model.FindEntityType(node.Method.GetGenericArguments()[0]) is { } set
        && MapsTable(set)
      )
      {
        Found = true;
        return node;
      }
      if (
        node.Method.IsGenericMethod
        && node.Method.GetGenericMethodDefinition() == EfPropertyMethod
        && node.Arguments[1] is ConstantExpression { Value: string name }
        && Navigation(node.Arguments[0].Type, name) is { } target
        && MapsTable(target)
      )
      {
        Found = true;
        return node;
      }
      return base.VisitMethodCall(node);
    }

    private static bool IsQueryable(Type type) => typeof(IQueryable).IsAssignableFrom(type);

    private IEntityType? QueriedEntity(Type type)
    {
      var queryable =
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IQueryable<>)
          ? type
          : type.GetInterfaces()
            .FirstOrDefault(i =>
              i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQueryable<>)
            );
      return queryable is null ? null : model.FindEntityType(queryable.GetGenericArguments()[0]);
    }

    private static bool TryEvaluate(Expression? node, out object? value)
    {
      value = null;
      if (node is ConstantExpression constant)
      {
        value = constant.Value;
        return true;
      }
      if (node is not MemberExpression member)
        return false;
      object? owner = null;
      if (
        member.Expression is not null
        && (!TryEvaluate(member.Expression, out owner) || owner is null)
      )
        return false;
      try
      {
        switch (member.Member)
        {
          case FieldInfo field:
            value = field.GetValue(owner);
            return true;
          case PropertyInfo property:
            value = property.GetValue(owner);
            return true;
          default:
            return false;
        }
      }
      catch (TargetInvocationException)
      {
        return false;
      }
    }

    private IEntityType? Navigation(Type? declaringType, string name)
    {
      if (declaringType is null || model.FindEntityType(declaringType) is not { } entity)
        return null;
      return (entity.FindNavigation(name)?.TargetEntityType)
        ?? entity.FindSkipNavigation(name)?.TargetEntityType;
    }

    private bool MapsTable(IEntityType entity) =>
      entity
        .GetDerivedTypesInclusive()
        .Any(e =>
          e.GetTableMappings()
            .Any(m => m.Table.Name == table.Name && m.Table.Schema == table.Schema)
        );
  }
}
