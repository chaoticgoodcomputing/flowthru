using System.Runtime.CompilerServices;
using Flowthru.Data.Schema;

namespace Flowthru.Data.Catalog;

/// <summary>
/// An XML fixture for an FUnit item test (ADR 0015): one document holding a
/// single-value item. For that test, the item is bound to this file instead
/// of its own <c>.Bind</c>, whatever it's stored as in production.
/// </summary>
/// <example>
/// <code>
/// [XmlFixture("Fixtures/limits_zero_batch.xml")]
/// [Fails(label: "batch size should be positive")]
/// public void ZeroBatchSize_FailsTheCheck() { }
/// </code>
/// </example>
[FixtureHolds(
  FixtureShapes.Value,
  typeof(IStructuredSerializable),
  Requirement = "a [FlowthruSchema] record"
)]
public sealed class XmlFixtureAttribute : FixtureAttribute
{
  /// <summary>Name the XML fixture at <paramref name="path"/>.</summary>
  /// <param name="path">The fixture file, relative to this source file.</param>
  /// <param name="sourceFilePath">Filled in by the compiler.</param>
  public XmlFixtureAttribute(string path, [CallerFilePath] string sourceFilePath = "")
    : base(path, sourceFilePath) { }

  /// <inheritdoc/>
  public override IBinding<T> CreateBinding<T>() =>
    InvokeGeneric<IBinding<T>>(
      typeof(XmlFixtureAttribute),
      nameof(Document),
      SchemaTypeOf<T>(),
      ResolvedPath
    );

  private static IBinding<T> Document<T>(string path)
    where T : notnull, IStructuredSerializable => new XmlBinding<T>().AtPath(path);
}
