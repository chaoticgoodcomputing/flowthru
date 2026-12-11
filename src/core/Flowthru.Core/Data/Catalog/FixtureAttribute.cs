using System.Reflection;
using Flowthru.Data.Schema;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Names a fixture file for an FUnit item test, and the format it's stored in.
/// For that test, the item is bound to the fixture instead of its
/// own <c>.Bind</c>, so a check can be tested against a CSV or JSON file
/// whatever the item is stored as.
/// </summary>
/// <remarks>
/// <para>
/// Each format ships its own subclass (<see cref="JsonFixtureAttribute"/>,
/// <c>CsvFixtureAttribute</c>, …) with its options as named properties.
/// Stacking several on one test runs it once per fixture.
/// </para>
/// <para>
/// A relative <see cref="Path"/> resolves against the directory of the source
/// file the attribute is written in; Flowthru prescribes no fixture layout.
/// Subclasses pass the caller's file through a <c>[CallerFilePath]</c>
/// constructor parameter.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public abstract class FixtureAttribute : Attribute
{
  /// <summary>Name the fixture at <paramref name="path"/>.</summary>
  /// <param name="path">The fixture file, relative to <paramref name="sourceFilePath"/>.</param>
  /// <param name="sourceFilePath">The source file the attribute is written in.</param>
  protected FixtureAttribute(string path, string sourceFilePath)
  {
    Path = path ?? throw new ArgumentNullException(nameof(path));
    SourceFilePath = sourceFilePath ?? "";
  }

  /// <summary>The fixture file as written.</summary>
  public string Path { get; }

  /// <summary>The source file the attribute is written in.</summary>
  public string SourceFilePath { get; }

  /// <summary>
  /// The fixture file's full path: <see cref="Path"/> resolved against the
  /// directory of <see cref="SourceFilePath"/>.
  /// </summary>
  public string ResolvedPath =>
    System.IO.Path.IsPathRooted(Path) || SourceFilePath.Length == 0
      ? Path
      : System.IO.Path.GetFullPath(
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(SourceFilePath) ?? "", Path)
      );

  /// <summary>
  /// The binding description that reads this fixture as an item of type
  /// <typeparamref name="T"/>. Performs no I/O.
  /// </summary>
  /// <exception cref="NotSupportedException">
  /// The format can't represent <typeparamref name="T"/>.
  /// </exception>
  public abstract IBinding<T> CreateBinding<T>()
    where T : notnull;

  /// <summary>
  /// The row type of <typeparamref name="T"/> when it is
  /// <c>IEnumerable&lt;TRow&gt;</c>; otherwise <c>null</c>.
  /// </summary>
  protected static Type? RowTypeOf<T>() =>
    typeof(T).IsGenericType && typeof(T).GetGenericTypeDefinition() == typeof(IEnumerable<>)
      ? typeof(T).GetGenericArguments()[0]
      : null;

  /// <summary>
  /// The schema type of <typeparamref name="T"/>: its row type for a row item,
  /// otherwise <typeparamref name="T"/> itself. Checks it first against the
  /// rule this fixture's <see cref="FixtureHoldsAttribute"/> declares, the
  /// same rule FUnit's analyzer reports as FU202, so a fixture's binding
  /// needn't restate it. A fixture that declares no rule holds anything.
  /// </summary>
  /// <exception cref="NotSupportedException">
  /// The format can't hold <typeparamref name="T"/>.
  /// </exception>
  protected Type SchemaTypeOf<T>()
  {
    var row = RowTypeOf<T>();
    var schema = row ?? typeof(T);
    if (GetType().GetCustomAttribute<FixtureHoldsAttribute>() is not { } rule)
      return schema;
    if (row is not null && !rule.Shapes.HasFlag(FixtureShapes.Rows))
      throw Unsupported<T>($"it holds a single value, and the item holds rows of {row.Name}");
    if (row is null && !rule.Shapes.HasFlag(FixtureShapes.Value))
      throw Unsupported<T>($"it holds rows, and the item holds a single {schema.Name}");
    var missing = rule.SchemaInterfaces.FirstOrDefault(i => !i.IsAssignableFrom(schema));
    if (missing is not null)
      throw Unsupported<T>(
        rule.Requirement is null
          ? $"{schema.Name} doesn't implement {missing.Name}"
          : $"{schema.Name} isn't {rule.Requirement}"
      );
    return schema;
  }

  /// <summary>
  /// Call the static generic method <paramref name="name"/> declared on
  /// <paramref name="owner"/>, closed over <paramref name="typeArgument"/>.
  /// Lets a fixture build a binding whose type constraints it can only check
  /// at run time.
  /// </summary>
  protected static TResult InvokeGeneric<TResult>(
    Type owner,
    string name,
    Type typeArgument,
    params object?[] arguments
  )
  {
    var method =
      owner.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
      ?? throw new MissingMethodException(owner.FullName, name);
    try
    {
      return (TResult)method.MakeGenericMethod(typeArgument).Invoke(null, arguments)!;
    }
    catch (TargetInvocationException ex) when (ex.InnerException is not null)
    {
      throw ex.InnerException;
    }
  }

  /// <summary>The error for a type this fixture's format can't hold.</summary>
  protected NotSupportedException Unsupported<T>(string requirement) =>
    new(
      $"{GetType().Name} \"{Path}\" can't hold {BindingContext.NameOf(typeof(T))}: {requirement}."
    );
}

/// <summary>
/// A JSON fixture: an array of rows for a row item, one document for a
/// single-value item. The recommended default fixture format: it's
/// hand-editable and, unlike CSV, keeps null distinct from <c>""</c> and
/// keeps numeric types.
/// </summary>
/// <example>
/// <code>
/// [JsonFixture("Fixtures/companies_typical.json")]
/// public void Typical_PassesEveryCheck() { }
/// </code>
/// </example>
[FixtureHolds(
  FixtureShapes.Rows | FixtureShapes.Value,
  typeof(IStructuredSerializable),
  Requirement = "a [FlowthruSchema] record"
)]
public sealed class JsonFixtureAttribute : FixtureAttribute
{
  /// <summary>Name the JSON fixture at <paramref name="path"/>.</summary>
  /// <param name="path">The fixture file, relative to this source file.</param>
  /// <param name="sourceFilePath">Filled in by the compiler.</param>
  public JsonFixtureAttribute(
    string path,
    [System.Runtime.CompilerServices.CallerFilePath] string sourceFilePath = ""
  )
    : base(path, sourceFilePath) { }

  /// <inheritdoc/>
  public override IBinding<T> CreateBinding<T>()
  {
    var schema = SchemaTypeOf<T>();
    return InvokeGeneric<IBinding<T>>(
      typeof(JsonFixtureAttribute),
      RowTypeOf<T>() is null ? nameof(Document) : nameof(Rows),
      schema,
      ResolvedPath
    );
  }

  private static IBinding<IEnumerable<TRow>> Rows<TRow>(string path)
    where TRow : notnull, IStructuredSerializable => new JsonArrayBinding<TRow>().AtPath(path);

  private static IBinding<T> Document<T>(string path)
    where T : notnull, IStructuredSerializable => new JsonBinding<T>().AtPath(path);
}
