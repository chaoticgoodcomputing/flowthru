using System.Linq.Expressions;
using Flowthru.Tests.Kits;

namespace Flowthru.Misc.DataFrames.Tests.Laws;

/// <summary>
/// Laws every <see cref="IFrameQueryProvider"/> must satisfy: queries it
/// creates are <see cref="TypedFrame{T}"/>s over exactly the expression given
/// and stay on this provider as operations chain, and a frame's expression
/// compiles to a native frame and materializes to a sequence of rows.
/// </summary>
[LawsFor(typeof(IFrameQueryProvider))]
public abstract class IFrameQueryProviderLaws
{
  /// <summary>Build the provider under test.</summary>
  protected abstract IFrameQueryProvider CreateProvider();

  /// <summary>A row the laws query.</summary>
  public sealed class Row
  {
    /// <summary>A key.</summary>
    public int Id { get; set; }
  }

  /// <summary>Creating a query gives a frame over that expression, on this provider.</summary>
  [Test]
  public void CreateQueryWrapsTheExpressionLaw()
  {
    var provider = CreateProvider();
    var root = new TypedFrame<Row>(provider);
    var expression = root.Where(r => r.Id > 0).Expression;

    var query = provider.CreateQuery<Row>(expression);

    Assert.That(query, Is.InstanceOf<TypedFrame<Row>>());
    Assert.That(query.Expression, Is.SameAs(expression));
    Assert.That(query.Provider, Is.SameAs(provider));
  }

  /// <summary>Chained operations stay on the provider the frame started on.</summary>
  [Test]
  public void ChainedOperationsStayOnTheProviderLaw()
  {
    var provider = CreateProvider();

    var chained = new TypedFrame<Row>(provider).Where(r => r.Id > 0).Take(3);

    Assert.That(chained.Provider, Is.SameAs(provider));
    Assert.That(chained.Expression, Is.InstanceOf<MethodCallExpression>());
  }

  /// <summary>A frame's expression compiles to a native frame object.</summary>
  [Test]
  public void CompileYieldsANativeFrameLaw()
  {
    var provider = CreateProvider();

    var native = provider.Compile(new TypedFrame<Row>(provider).Where(r => r.Id > 0).Expression);

    Assert.That(native, Is.Not.Null);
  }

  /// <summary>A frame's expression materializes to a sequence of rows (possibly empty), never null.</summary>
  [Test]
  public void MaterializeYieldsRowsLaw()
  {
    var provider = CreateProvider();

    var rows = provider.Materialize<Row>(new TypedFrame<Row>(provider).Expression);

    Assert.That(rows, Is.Not.Null);
    Assert.That(() => rows.ToList(), Throws.Nothing);
  }
}
