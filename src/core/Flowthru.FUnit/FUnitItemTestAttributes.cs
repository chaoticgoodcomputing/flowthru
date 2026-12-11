using System.Diagnostics.CodeAnalysis;

namespace Flowthru.Step.Testing;

/// <summary>
/// Marks a class nested in a catalog as the item tests of one item (ADR 0015).
/// The class derives from <see cref="FUnitCatalogContext"/>; each test names a
/// fixture with a <c>FixtureAttribute</c> (<c>[JsonFixture]</c>,
/// <c>[CsvFixture]</c>, …) or is marked <see cref="FUnitItemTestAttribute"/>.
/// </summary>
/// <param name="itemName">The catalog property that declares the item: <c>nameof(Companies)</c>.</param>
/// <example>
/// <code>
/// [FUnitItemTests(nameof(Companies))]
/// public class CompaniesTests : FUnitCatalogContext
/// {
///   [JsonFixture("Fixtures/companies_duplicate_id.json")]
///   [Fails(label: "ids should be unique")]
///   public void DuplicateId() { }
/// }
/// </code>
/// </example>
[ExcludeFromCodeCoverage]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class FUnitItemTestsAttribute(string itemName) : Attribute
{
  /// <summary>The catalog property that declares the item under test.</summary>
  public string ItemName { get; } = itemName;
}

/// <summary>
/// Marks an item test that builds its own rows in memory and evaluates them
/// with <see cref="FUnitCatalogContext.Evaluate{TRow}(IEnumerable{TRow})"/>,
/// instead of naming a fixture file.
/// </summary>
[ExcludeFromCodeCoverage]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class FUnitItemTestAttribute : Attribute { }

/// <summary>
/// Base of the outcome attributes, which name a check by its exact label.
/// </summary>
public abstract class CheckOutcomeAttribute : Attribute
{
  private protected CheckOutcomeAttribute(string label)
  {
    Label = label ?? throw new ArgumentNullException(nameof(label));
  }

  /// <summary>The check's label, as declared (or a <c>BuiltinChecks</c> constant).</summary>
  public string Label { get; }
}

/// <summary>
/// The check labelled <see cref="CheckOutcomeAttribute.Label"/> fails on the
/// test's fixture. Together, a test's <c>[Fails]</c> attributes are the exact
/// set of failures: every other check must pass or be skipped, and a test
/// with none asserts that nothing fails.
/// </summary>
[ExcludeFromCodeCoverage]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class FailsAttribute(string label) : CheckOutcomeAttribute(label) { }

/// <summary>
/// The check labelled <see cref="CheckOutcomeAttribute.Label"/> ran and
/// passed (not merely skipped). Use it to pin a boundary.
/// </summary>
[ExcludeFromCodeCoverage]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class PassesAttribute(string label) : CheckOutcomeAttribute(label) { }

/// <summary>
/// The check labelled <see cref="CheckOutcomeAttribute.Label"/> was skipped
/// because a check it depends on failed.
/// </summary>
[ExcludeFromCodeCoverage]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class SkipsAttribute(string label) : CheckOutcomeAttribute(label) { }

/// <summary>
/// The test's fixture doesn't load: the file is missing, malformed, or
/// lacks a field the item's rows need. Without it, a fixture that doesn't
/// load fails the test, whatever its outcome attributes say; with it, a
/// fixture that loads fails the test.
/// </summary>
/// <param name="messageContaining">
/// Text the load error's message must contain (ordinal, case-sensitive);
/// <c>null</c> accepts any load error.
/// </param>
/// <example>
/// <code>
/// [CsvFixture("Fixtures/companies_missing_rating_column.csv")]
/// [FailsToLoad(messageContaining: "rating")]
/// public void MissingRatingColumn_FailsToLoad() { }
/// </code>
/// </example>
[ExcludeFromCodeCoverage]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class FailsToLoadAttribute(string? messageContaining = null) : Attribute
{
  /// <summary>Text the load error's message must contain; <c>null</c> for any.</summary>
  public string? MessageContaining { get; } = messageContaining;
}
