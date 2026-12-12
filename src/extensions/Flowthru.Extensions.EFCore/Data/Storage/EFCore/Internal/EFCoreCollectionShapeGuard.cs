using System.Collections;
using System.Collections.Immutable;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// Rejects, when an adapter is built, the entity shapes that EF Core maps but
/// can't round-trip through a Flowthru adapter, so a bad shape fails before
/// the pipeline runs instead of mid-flow or, worse, silently.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Non-owned navigations.</strong> A nested record with a key (for
/// example <c>IReadOnlyList&lt;Child&gt;</c> where <c>Child</c> has an
/// <c>Id</c>) maps by convention to a related table. The adapters load with
/// no <c>Include</c> unless the item's query adds one, so the property reads
/// back empty with no error. A navigation the query includes passes. Owned
/// types (<c>OwnsMany</c> / <c>OwnsOne</c>, with or without <c>ToJson()</c>)
/// load with their owner and are allowed.
/// </para>
/// <para>
/// <strong><see cref="ImmutableArray{T}"/>.</strong> EF Core can't snapshot
/// it for change tracking or materialize it on load, even with a value
/// converter.
/// </para>
/// <para>
/// <strong>Fixed-size initializers on owned collections.</strong> EF Core
/// adds loaded owned entities to the collection the constructor created; a
/// <c>= []</c> initializer on an <c>IReadOnlyList&lt;T&gt;</c> is fixed-size,
/// so every load would throw.
/// </para>
/// <para>
/// Dictionaries need no check here: EF Core's own model validation already
/// rejects an unmapped <c>IReadOnlyDictionary&lt;TKey, TValue&gt;</c> when the
/// adapter builds the model.
/// </para>
/// </remarks>
internal static class EFCoreCollectionShapeGuard
{
  /// <summary>
  /// Checks <typeparamref name="T"/>'s mapping in <paramref name="context"/>.
  /// A non-owned navigation passes only when <paramref name="queryCustomizer"/>
  /// includes it.
  /// </summary>
  public static void Validate<T>(
    DbContext context,
    Func<IQueryable<T>, IQueryable<T>>? queryCustomizer
  )
    where T : class
  {
    var entityType = context.Model.FindEntityType(typeof(T));
    if (entityType is null)
      return;
    var included = queryCustomizer is null
      ? new HashSet<string>()
      : IncludedNavigations.Of(queryCustomizer(context.Set<T>()).Expression);
    Validate(entityType, context, included, new HashSet<IEntityType>());
  }

  private static void Validate(
    IEntityType entityType,
    DbContext context,
    IReadOnlySet<string> included,
    HashSet<IEntityType> seen
  )
  {
    if (!seen.Add(entityType))
      return;

    foreach (var property in entityType.GetDeclaredProperties())
    {
      if (IsImmutableArray(property.ClrType))
      {
        var element = property.ClrType.GetGenericArguments()[0];
        throw new InvalidOperationException(
          $"Property '{Describe(entityType, property.Name)}' is an ImmutableArray<{element.Name}>, "
            + $"which EF Core can't track or load (DbContext '{context.GetType().Name}'). "
            + $"Use IReadOnlyList<{element.Name}> instead; it is stored as a JSON column "
            + "and is just as immutable from the schema's side."
        );
      }
    }

    foreach (var skip in entityType.GetDeclaredSkipNavigations())
    {
      if (!included.Contains(skip.Name))
        throw NotLoaded(entityType, skip.Name, skip.TargetEntityType, context);
    }

    foreach (var navigation in entityType.GetDeclaredNavigations())
    {
      if (!navigation.ForeignKey.IsOwnership)
      {
        if (!included.Contains(navigation.Name))
          throw NotLoaded(entityType, navigation.Name, navigation.TargetEntityType, context);
        continue;
      }
      if (navigation.IsOnDependent)
        continue;

      if (navigation.IsCollection)
        RejectFixedSizeInitializer(entityType, navigation, context);
      // Includes name the root's navigations only; an owned type's own
      // navigations have to be owned too.
      Validate(navigation.TargetEntityType, context, new HashSet<string>(), seen);
    }
  }

  private static InvalidOperationException NotLoaded(
    IEntityType entityType,
    string name,
    IEntityType target,
    DbContext context
  ) =>
    new(
      $"Property '{Describe(entityType, name)}' maps to the related entity '{target.ClrType.Name}' "
        + $"(DbContext '{context.GetType().Name}'). Flowthru's EF Core adapters load without "
        + "Include, so the property would read back empty and its data would be lost. "
        + "Map it as an owned type in OnModelCreating, for example "
        + $"modelBuilder.Entity<{entityType.ClrType.Name}>().OwnsMany(e => e.{name}, b => b.ToJson()) "
        + "(OwnsOne for a single record), Include it in the item's query, or Ignore() it if it "
        + "isn't stored."
    );

  /// <summary>
  /// Builds an instance the way EF Core does on load and fails when the owned
  /// collection's initial value can't be added to.
  /// </summary>
  private static void RejectFixedSizeInitializer(
    IEntityType entityType,
    INavigation navigation,
    DbContext context
  )
  {
    if (navigation.PropertyInfo is not { CanRead: true } propertyInfo)
      return;

    object? initial;
    try
    {
      var instance = Activator.CreateInstance(entityType.ClrType, nonPublic: true);
      initial = instance is null ? null : propertyInfo.GetValue(instance);
    }
    catch
    {
      // No usable parameterless constructor: EF Core binds a constructor
      // instead, and there's no initializer to inspect.
      return;
    }

    if (initial is IList { IsFixedSize: true } or IList { IsReadOnly: true })
    {
      throw new InvalidOperationException(
        $"Owned collection '{Describe(entityType, navigation.Name)}' starts as a fixed-size "
          + $"{initial.GetType().Name} (DbContext '{context.GetType().Name}'), so EF Core can't add "
          + "loaded rows to it and every load would fail. Remove the initializer (mark the property "
          + "'required' instead) or initialize it with 'new List<T>()'."
      );
    }
  }

  private static bool IsImmutableArray(Type type) =>
    (Nullable.GetUnderlyingType(type) ?? type) is { IsGenericType: true } t
    && t.GetGenericTypeDefinition() == typeof(ImmutableArray<>);

  private static string Describe(IEntityType entityType, string member) =>
    $"{entityType.ClrType.Name}.{member}";

  /// <summary>
  /// The root-level navigation names a query <c>Include</c>s, by lambda
  /// (<c>Include(e =&gt; e.Children)</c>, filtered or not) or by string path
  /// (<c>Include("Children.Grandchildren")</c> includes <c>Children</c>).
  /// </summary>
  private sealed class IncludedNavigations : ExpressionVisitor
  {
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);

    public static HashSet<string> Of(Expression expression)
    {
      var visitor = new IncludedNavigations();
      visitor.Visit(expression);
      return visitor._names;
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
      if (
        node.Method.DeclaringType == typeof(EntityFrameworkQueryableExtensions)
        && node.Method.Name == nameof(EntityFrameworkQueryableExtensions.Include)
        && node.Arguments.Count == 2
      )
      {
        switch (StripQuotes(node.Arguments[1]))
        {
          case LambdaExpression lambda when RootMember(lambda) is { } name:
            _names.Add(name);
            break;
          case ConstantExpression { Value: string path }:
            _names.Add(path.Split('.')[0]);
            break;
        }
      }
      return base.VisitMethodCall(node);
    }

    private static Expression StripQuotes(Expression e) =>
      e is UnaryExpression { NodeType: ExpressionType.Quote } quote ? quote.Operand : e;

    /// <summary>The member read straight off the lambda's parameter, wherever it sits in the body.</summary>
    private static string? RootMember(LambdaExpression lambda)
    {
      var finder = new RootMemberFinder(lambda.Parameters[0]);
      finder.Visit(lambda.Body);
      return finder.Name;
    }

    private sealed class RootMemberFinder(ParameterExpression parameter) : ExpressionVisitor
    {
      public string? Name { get; private set; }

      protected override Expression VisitMember(MemberExpression node)
      {
        var inner = node.Expression;
        while (
          inner
            is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.TypeAs } cast
        )
          inner = cast.Operand;
        if (inner == parameter)
        {
          Name ??= node.Member.Name;
          return node;
        }
        return base.VisitMember(node);
      }
    }
  }
}
