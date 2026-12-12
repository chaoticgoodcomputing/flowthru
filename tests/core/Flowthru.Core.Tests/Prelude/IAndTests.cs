using Flowthru.Prelude;

namespace Flowthru.Core.Tests.Prelude;

/// <summary>
/// <see cref="IAnd{A, B}"/>: a type that implements it over itself converts
/// to the intersection of any interfaces it has, and its projections are the
/// value itself.
/// </summary>
[TestFixture]
public class IAndTests
{
  private interface IReads
  {
    string Read();
  }

  private interface IWrites
  {
    string Write();
  }

  private interface IStages
  {
    string Stage();
  }

  private sealed class Both : IReads, IWrites, IStages, IAnd<Both, Both>
  {
    public string Read() => "read";

    public string Write() => "write";

    public string Stage() => "stage";

    public Both Left => this;

    public Both Right => this;
  }

  [Test]
  public void ConvertsToTheIntersectionOfItsInterfaces()
  {
    IAnd<IReads, IWrites> both = new Both();

    Assert.That(both.Left.Read(), Is.EqualTo("read"));
    Assert.That(both.Right.Write(), Is.EqualTo("write"));
  }

  [Test]
  public void NestsForMoreThanTwoConjuncts()
  {
    IAnd<IStages, IAnd<IReads, IWrites>> three = new Both();

    Assert.That(three.Left.Stage(), Is.EqualTo("stage"));
    Assert.That(three.Right.Left.Read(), Is.EqualTo("read"));
    Assert.That(three.Right.Right.Write(), Is.EqualTo("write"));
  }
}
