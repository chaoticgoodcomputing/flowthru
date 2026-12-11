using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// A fixture's binding reads the format rule its <see cref="FixtureHoldsAttribute"/>
/// declares, the same rule FUnit's analyzer reports as FU202, so
/// the two can't drift.
/// </summary>
[TestFixture]
public class FixtureAttributeTests
{
  public sealed class Plain { }

  [FixtureHolds(FixtureShapes.Rows, typeof(IFlatSchema), Requirement = "a flat record")]
  private sealed class RowsFixtureAttribute(string path) : FixtureAttribute(path, "")
  {
    public override IBinding<T> CreateBinding<T>() =>
      throw new InvalidOperationException($"held {SchemaTypeOf<T>().Name}");
  }

  [FixtureHolds(FixtureShapes.Value, typeof(IStructuredSerializable))]
  private sealed class ValueFixtureAttribute(string path) : FixtureAttribute(path, "")
  {
    public override IBinding<T> CreateBinding<T>() =>
      throw new InvalidOperationException($"held {SchemaTypeOf<T>().Name}");
  }

  private sealed class RulelessFixtureAttribute(string path) : FixtureAttribute(path, "")
  {
    public override IBinding<T> CreateBinding<T>() =>
      throw new InvalidOperationException($"held {SchemaTypeOf<T>().Name}");
  }

  [Test]
  public void ARowItemOfTheRequiredSchema_IsHeld_AsItsRowType() =>
    Assert.That(
      () => new RowsFixtureAttribute("rows.x").CreateBinding<IEnumerable<JsonExtArrayRow>>(),
      Throws.InvalidOperationException.With.Message.EqualTo("held JsonExtArrayRow")
    );

  [Test]
  public void ASingleValue_ForARowsOnlyFormat_IsUnsupported() =>
    Assert.That(
      () => new RowsFixtureAttribute("one.x").CreateBinding<JsonExtArrayRow>(),
      Throws
        .TypeOf<NotSupportedException>()
        .With.Message.EqualTo(
          "RowsFixtureAttribute \"one.x\" can't hold JsonExtArrayRow: "
            + "it holds rows, and the item holds a single JsonExtArrayRow."
        )
    );

  [Test]
  public void Rows_ForAValueOnlyFormat_AreUnsupported() =>
    Assert.That(
      () => new ValueFixtureAttribute("rows.x").CreateBinding<IEnumerable<JsonExtArrayRow>>(),
      Throws
        .TypeOf<NotSupportedException>()
        .With.Message.EndsWith(
          ": it holds a single value, and the item holds rows of JsonExtArrayRow."
        )
    );

  [Test]
  public void Rows_ForAValueOnlyFormat_NameTheItemTypeAsCSharpWould() =>
    Assert.That(
      () => new ValueFixtureAttribute("rows.x").CreateBinding<IEnumerable<JsonExtArrayRow>>(),
      Throws
        .TypeOf<NotSupportedException>()
        .With.Message.StartsWith(
          "ValueFixtureAttribute \"rows.x\" can't hold IEnumerable<JsonExtArrayRow>: "
        )
    );

  [Test]
  public void ASchemaMissingARequiredInterface_IsUnsupported_InTheDeclaredWords() =>
    Assert.That(
      () => new RowsFixtureAttribute("rows.x").CreateBinding<IEnumerable<Plain>>(),
      Throws.TypeOf<NotSupportedException>().With.Message.EndsWith(": Plain isn't a flat record.")
    );

  [Test]
  public void ASchemaMissingARequiredInterface_WithNoRequirementWords_NamesTheInterface() =>
    Assert.That(
      () => new ValueFixtureAttribute("one.x").CreateBinding<Plain>(),
      Throws
        .TypeOf<NotSupportedException>()
        .With.Message.EndsWith(": Plain doesn't implement IStructuredSerializable.")
    );

  [Test]
  public void AFormatThatDeclaresNoRule_HoldsAnything() =>
    Assert.That(
      () => new RulelessFixtureAttribute("any.x").CreateBinding<IEnumerable<Plain>>(),
      Throws.InvalidOperationException.With.Message.EqualTo("held Plain")
    );
}
