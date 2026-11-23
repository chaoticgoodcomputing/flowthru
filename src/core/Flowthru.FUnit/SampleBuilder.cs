using System.Reflection;
using Flowthru.Data.Catalog;
using Flowthru.Prelude;

namespace Flowthru.Step.Testing;

/// <summary>
/// Helpers for constructing typed sample data inside step tests.
/// Resolved off <see cref="FUnitContext.Samples"/>, e.g.
/// <c>Samples.Of(row1, row2)</c>,
/// <c>Samples.Generate(10, i =&gt; new Foo { Id = i })</c>, or
/// <c>Samples.FromCsv&lt;Row&gt;("MyTests.Data.sample.csv")</c>.
/// </summary>
public class SampleBuilder
{
  /// <summary>Wrap explicit instances into an <see cref="IEnumerable{T}"/>.</summary>
  public IEnumerable<T> Of<T>(params T[] items) => items;

  /// <summary>
  /// Lift explicit instances into a streaming <see cref="FlowSource{T}"/> — the
  /// streaming counterpart of <see cref="Of{T}"/>. Equivalent to
  /// <c>Samples.Of(items).AsStream()</c>; provided so a streaming step test can
  /// build its input as tersely as an eager one.
  /// </summary>
  public FlowSource<T> Source<T>(params T[] items) => FlowSource.FromEnumerable(items);

  /// <summary>
  /// Generate <paramref name="count"/> rows by invoking
  /// <paramref name="factory"/> with the zero-based row index.
  /// </summary>
  public IEnumerable<T> Generate<T>(int count, Func<int, T> factory)
  {
    for (var i = 0; i < count; i++)
    {
      yield return factory(i);
    }
  }

  /// <summary>
  /// Load the rows of a fixture file, to build on with
  /// <see cref="SampleRows{T}.Append"/> and <see cref="SampleRows{T}.Change(Func{T, bool}, Func{T, T})"/>:
  /// <c>Samples.FromFixture&lt;CompanySchema&gt;(new JsonFixtureAttribute("Fixtures/companies_typical.json"))</c>.
  /// A relative path resolves against the source file the fixture is written in.
  /// </summary>
  /// <exception cref="InvalidOperationException">The fixture can't be read.</exception>
  public SampleRows<TRow> FromFixture<TRow>(FixtureAttribute fixture)
    where TRow : notnull
  {
    ArgumentNullException.ThrowIfNull(fixture);
    var adapter = fixture
      .CreateBinding<IEnumerable<TRow>>()
      .CreateAdapter(BindingContext.Empty.ForItem(fixture.Path));
    return adapter.Load().Run().GetAwaiter().GetResult() switch
    {
      EffResult<IEnumerable<TRow>>.Success ok => new SampleRows<TRow>(ok.Value),
      EffResult<IEnumerable<TRow>>.Failure failure => throw new InvalidOperationException(
        $"Fixture \"{fixture.ResolvedPath}\" can't be read: {failure.Error.Message}"
      ),
      _ => throw new InvalidOperationException("Unreachable: EffResult is a closed sum"),
    };
  }

  /// <summary>
  /// Loads CSV rows from an embedded resource in the calling assembly.
  /// The resource must be a valid CSV file whose column header names match
  /// the public properties of <typeparamref name="T"/> (case-insensitive).
  /// </summary>
  /// <typeparam name="T">Target row type. Must have a parameterless constructor.</typeparam>
  /// <param name="resourcePath">
  /// The fully-qualified embedded resource name
  /// (e.g. <c>"MyTests.Data.sample.csv"</c>).
  /// </param>
  /// <exception cref="InvalidOperationException">
  /// Thrown if the resource is missing or empty. Surfaces the assembly
  /// name in the message so the &lt;EmbeddedResource&gt; project-file
  /// fix-up is discoverable from the failure alone.
  /// </exception>
  public IEnumerable<T> FromCsv<T>(string resourcePath)
    where T : new()
  {
    var callingAssembly = Assembly.GetCallingAssembly();
    using var stream =
      callingAssembly.GetManifestResourceStream(resourcePath)
      ?? throw new InvalidOperationException(
        $"Embedded resource '{resourcePath}' not found in assembly '{callingAssembly.GetName().Name}'. "
          + "Ensure the file is included with <EmbeddedResource> in the project file."
      );

    using var reader = new System.IO.StreamReader(stream);

    var header =
      reader.ReadLine()
      ?? throw new InvalidOperationException($"CSV resource '{resourcePath}' is empty.");

    var columns = header.Split(',');
    var props = typeof(T)
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    string? line;
    while ((line = reader.ReadLine()) != null)
    {
      if (string.IsNullOrWhiteSpace(line))
      {
        continue;
      }

      var values = line.Split(',');
      var instance = new T();

      for (var i = 0; i < Math.Min(columns.Length, values.Length); i++)
      {
        if (!props.TryGetValue(columns[i].Trim(), out var prop) || !prop.CanWrite)
        {
          continue;
        }

        var value = Convert.ChangeType(values[i].Trim(), prop.PropertyType);
        prop.SetValue(instance, value);
      }

      yield return instance;
    }
  }
}
