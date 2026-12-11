using System.ComponentModel;
using System.Reflection;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Step.Testing;

/// <summary>
/// Base class for the item tests of one catalog item. Nest the
/// subclass in the catalog and mark it
/// <see cref="FUnitItemTestsAttribute"/>; FUnit's source generator turns each
/// test into a test-framework test.
/// </summary>
/// <remarks>
/// <para>
/// A test with fixture attributes runs once per fixture. For that run, the
/// item is bound to the fixture instead of its own <c>.Bind</c>, every check
/// is evaluated at full depth (the built-in checks, then the declared ones,
/// with every observation computed for <c>report.Observed&lt;T&gt;(label:)</c>),
/// the outcome attributes (<see cref="FailsAttribute"/>,
/// <see cref="PassesAttribute"/>, <see cref="SkipsAttribute"/>) are checked
/// against the report, and then the method body runs, receiving the typed
/// <see cref="ItemReport{TRow}"/> if it asks for one. A fixture that doesn't
/// load fails the test unless it's marked <see cref="FailsToLoadAttribute"/>;
/// it fails only that test.
/// </para>
/// <para>
/// Every evaluation is fresh: a new catalog instance, no check timings, no
/// check cache, no configuration overrides.
/// </para>
/// </remarks>
// FUnit's own base class ships in the library; FU002 is for test contexts.
#pragma warning disable FU002
public class FUnitCatalogContext : FUnitContext
#pragma warning restore FU002
{
  /// <summary>
  /// Evaluate the item's declared checks and observations against in-memory rows, for a
  /// <see cref="FUnitItemTestAttribute"/> test. The item's own binding is
  /// never used.
  /// </summary>
  /// <exception cref="InvalidOperationException">The item doesn't hold rows of <typeparamref name="TRow"/>.</exception>
  protected ItemReport<TRow> Evaluate<TRow>(IEnumerable<TRow> rows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    var item = DeclareItem(BindingReplacement.InMemory);
    if (item is not Item<IEnumerable<TRow>> rowItem)
      throw new InvalidOperationException(
        $"{Describe()} holds {ItemTypeName(item)}, not rows of {typeof(TRow).Name}; "
          + "pass rows of the item's row type, or use EvaluateValue for a single-value item."
      );
    var report = rowItem.Checks.EvaluateRows(rowItem.Label, rows);
    return new ItemReport<TRow>(
      new ItemReport(
        report.ItemLabel,
        report.Results,
        rowItem.Observations.Evaluate(rowItem.Label, rows).Observations
      )
    );
  }

  /// <summary>
  /// Evaluate a single-value item's declared checks and observations against
  /// <paramref name="value"/>, for a <see cref="FUnitItemTestAttribute"/> test.
  /// </summary>
  /// <exception cref="InvalidOperationException">The item doesn't hold a <typeparamref name="T"/>.</exception>
  protected ItemReport<T> EvaluateValue<T>(T value)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(value);
    var item = DeclareItem(BindingReplacement.InMemory);
    if (item is not Item<T> valueItem)
      throw new InvalidOperationException(
        $"{Describe()} holds {ItemTypeName(item)}, not {typeof(T).Name}."
      );
    var report = valueItem.Checks.EvaluateValue(valueItem.Label, value);
    return new ItemReport<T>(
      new ItemReport(
        report.ItemLabel,
        report.Results,
        valueItem.Observations.Evaluate(valueItem.Label, value).Observations
      )
    );
  }

  /// <summary>
  /// Run the fixture test <paramref name="methodName"/> against its fixture
  /// attribute at <paramref name="fixtureIndex"/> (in declaration order), whose
  /// path is <paramref name="fixturePath"/> as written. The index tells apart
  /// stacked fixtures that name one file. Called by the generated test runner.
  /// </summary>
  [EditorBrowsable(EditorBrowsableState.Never)]
  protected void RunItemTest(string methodName, int fixtureIndex, string fixturePath)
  {
    var testClass = ItemTestsClass();
    var method =
      testClass.GetMethod(
        methodName,
        BindingFlags.Public
          | BindingFlags.NonPublic
          | BindingFlags.Instance
          | BindingFlags.DeclaredOnly
      ) ?? throw new MissingMethodException(testClass.FullName, methodName);
    var fixture =
      method.GetCustomAttributes<FixtureAttribute>().ElementAtOrDefault(fixtureIndex) is { } indexed
      && indexed.Path == fixturePath
        ? indexed
        : throw new InvalidOperationException(
          $"{testClass.Name}.{methodName} has no fixture attribute #{fixtureIndex} for "
            + $"\"{fixturePath}\"; rebuild so the generated runner matches the attributes."
        );

    var item = DeclareItem(BindingReplacement.To(fixture));
    var report = ItemEvaluation.FullyAsync(item).GetAwaiter().GetResult();
    ItemOutcomes.Assert(
      $"{testClass.Name}.{methodName} [{fixture.Path}]",
      fixture.Path,
      report,
      method.GetCustomAttribute<FailsToLoadAttribute>(),
      method.GetCustomAttributes<CheckOutcomeAttribute>()
    );

    var parameters = method.GetParameters();
    object?[] arguments = parameters.Length switch
    {
      0 => [],
      1 when parameters[0].ParameterType.IsAssignableFrom(typeof(ItemReport)) => [report],
      1 when typeof(ItemReport).IsAssignableFrom(parameters[0].ParameterType) =>
      [
        Activator.CreateInstance(parameters[0].ParameterType, report),
      ],
      _ => throw new InvalidOperationException(
        $"{testClass.Name}.{methodName} must take no parameters or one ItemReport<TRow>."
      ),
    };
    try
    {
      method.Invoke(this, arguments);
    }
    catch (TargetInvocationException ex) when (ex.InnerException is not null)
    {
      System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
    }
  }

  /// <summary>
  /// A fresh catalog with the item bound through
  /// <paramref name="replacement"/>, and the declared item.
  /// </summary>
  private IItem DeclareItem(IBindingReplacement replacement)
  {
    var testClass = ItemTestsClass();
    var itemName = testClass.GetCustomAttribute<FUnitItemTestsAttribute>()!.ItemName;
    var catalogType =
      testClass.DeclaringType is { } declaring
      && typeof(CatalogAbstract).IsAssignableFrom(declaring)
        ? declaring
        : throw new InvalidOperationException(
          $"{testClass.Name} must be nested in the catalog that declares '{itemName}'."
        );
    var property =
      catalogType.GetProperty(
        itemName,
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
      )
      ?? throw new InvalidOperationException(
        $"Catalog {catalogType.Name} has no item property '{itemName}'."
      );
    CatalogAbstract catalog;
    try
    {
      catalog = (CatalogAbstract)
        ActivatorUtilities.CreateInstance(new CatalogServices(ServiceProvider), catalogType);
    }
    catch (InvalidOperationException ex)
    {
      throw new InvalidOperationException(
        $"Item tests construct catalog {catalogType.Name} from the test's Services, and "
          + $"couldn't: {ex.Message} Register its constructor's dependencies in a "
          + "[FUnitStubContainer], or let bindings resolve them late so it needs none.",
        ex
      );
    }
    // No configuration and no data root: item tests ignore overrides. The
    // test's services are there for a fixture binding that needs one.
    catalog.AttachBindingContext(
      new BindingContext(services: new CatalogServices(ServiceProvider))
    );
    catalog.ReplaceBinding(itemName, replacement);
    object? value;
    try
    {
      value = property.GetValue(catalog);
    }
    catch (TargetInvocationException ex) when (ex.InnerException is not null)
    {
      System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
      throw;
    }
    return value is IItem { Checking.Declared: not null } item
      ? item
      : throw new InvalidOperationException(
        $"Catalog {catalogType.Name}.{itemName} isn't declared with Declare(Item.Of<…>(…)), "
          + "so FUnit can't replace its binding."
      );
  }

  /// <summary>
  /// The test's services, plus an empty <see cref="IConfiguration"/> when the
  /// test registers none: item tests ignore configuration overrides, but a
  /// catalog may still take the host's configuration in its constructor.
  /// </summary>
  private sealed class CatalogServices(IServiceProvider services) : IServiceProvider
  {
    private static readonly IConfiguration EmptyConfiguration = new ConfigurationBuilder().Build();

    public object? GetService(Type serviceType) =>
      services.GetService(serviceType)
      ?? (serviceType == typeof(IConfiguration) ? EmptyConfiguration : null);
  }

  private Type ItemTestsClass()
  {
    for (var type = GetType(); type is not null; type = type.BaseType)
    {
      if (type.GetCustomAttribute<FUnitItemTestsAttribute>() is not null)
        return type;
    }
    throw new InvalidOperationException(
      $"{GetType().Name} derives from FUnitCatalogContext but isn't marked "
        + "[FUnitItemTests(nameof(<Item>))]."
    );
  }

  private string Describe()
  {
    var testClass = ItemTestsClass();
    return $"Item '{testClass.GetCustomAttribute<FUnitItemTestsAttribute>()!.ItemName}'";
  }

  private static string ItemTypeName(IItem item) =>
    item.GetType().IsGenericType
      ? Display(item.GetType().GetGenericArguments()[0])
      : item.GetType().Name;

  private static string Display(Type type) =>
    type.IsGenericType
      ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(Display))}>"
      : type.Name;
}
