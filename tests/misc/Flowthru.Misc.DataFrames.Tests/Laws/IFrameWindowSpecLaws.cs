using System.Linq.Expressions;
using Flowthru.Tests.Kits;

namespace Flowthru.Misc.DataFrames.Tests.Laws;

/// <summary>
/// Laws every <see cref="IFrameWindowSpec"/> must satisfy. A provider's
/// visitor reads a window through this interface, without the row type, so
/// the keys must be one-parameter lambdas over the row, in the order they
/// were added, each order key with its direction, and must not change once read.
/// </summary>
/// <remarks>
/// The subclass builds two specs over <see cref="Row"/>: one with no keys,
/// and one partitioned by <see cref="Row.Department"/> then <see cref="Row.Age"/>
/// and ordered by <see cref="Row.Salary"/> ascending then <see cref="Row.Name"/>
/// descending.
/// </remarks>
[LawsFor(typeof(IFrameWindowSpec))]
public abstract class IFrameWindowSpecLaws
{
  /// <summary>The row the specs are over.</summary>
  public sealed class Row
  {
    /// <summary>A partition key.</summary>
    public string Department { get; set; } = "";

    /// <summary>A second partition key.</summary>
    public int Age { get; set; }

    /// <summary>An ascending order key.</summary>
    public decimal Salary { get; set; }

    /// <summary>A descending order key.</summary>
    public string Name { get; set; } = "";
  }

  /// <summary>A spec with no partition or order keys: the whole frame is one window.</summary>
  protected abstract IFrameWindowSpec Unwindowed();

  /// <summary>
  /// A spec partitioned by Department then Age, ordered by Salary ascending
  /// then Name descending.
  /// </summary>
  protected abstract IFrameWindowSpec PartitionedThenOrdered();

  private static string MemberOf(LambdaExpression key) =>
    key.Body is MemberExpression member ? member.Member.Name : key.Body.ToString();

  /// <summary>A spec with no keys has none of either kind.</summary>
  [Test]
  public void UnwindowedHasNoKeysLaw()
  {
    var spec = Unwindowed();

    Assert.That(spec.PartitionByExpressions, Is.Empty);
    Assert.That(spec.OrderByExpressions, Is.Empty);
  }

  /// <summary>Keys come back in the order they were added, order keys with their direction.</summary>
  [Test]
  public void KeysKeepTheirOrderLaw()
  {
    var spec = PartitionedThenOrdered();

    Assert.That(
      spec.PartitionByExpressions.Select(MemberOf),
      Is.EqualTo(new[] { "Department", "Age" })
    );
    Assert.That(
      spec.OrderByExpressions.Select(o => (MemberOf(o.KeySelector), o.Descending)),
      Is.EqualTo(new[] { ("Salary", false), ("Name", true) })
    );
  }

  /// <summary>Every key is a one-parameter lambda over the row.</summary>
  [Test]
  public void KeysAreLambdasOverTheRowLaw()
  {
    var spec = PartitionedThenOrdered();
    var keys = spec.PartitionByExpressions.Concat(
      spec.OrderByExpressions.Select(o => o.KeySelector)
    );

    Assert.That(
      keys,
      Has.All.Matches<LambdaExpression>(k =>
        k.Parameters.Count == 1 && k.Parameters[0].Type == typeof(Row)
      )
    );
  }

  /// <summary>Reading the keys again gives the same keys.</summary>
  [Test]
  public void KeysAreStableLaw()
  {
    var spec = PartitionedThenOrdered();
    var partitions = spec.PartitionByExpressions.ToList();
    var orders = spec.OrderByExpressions.ToList();

    Assert.That(spec.PartitionByExpressions, Is.EqualTo(partitions));
    Assert.That(spec.OrderByExpressions, Is.EqualTo(orders));
  }
}
