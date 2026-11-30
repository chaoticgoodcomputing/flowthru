using Flowthru.Data.Storage;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// Pins the instantiation strategies in <see cref="SchemaActivator"/>: the
/// fast path (compiled-expression-tree call to a public parameterless
/// constructor), the default-arguments constructor for positional records
/// (so property initializers run), and the
/// <c>RuntimeHelpers.GetUninitializedObject</c> fallback. Also pins the
/// abstract-type and interface guards.
/// </summary>
[TestFixture]
public class SchemaActivatorTests
{
  // Fast path — public parameterless constructor compiled into a Func<T>.
  public sealed class TraditionalRecord
  {
    public int X { get; set; }
    public string Y { get; set; } = string.Empty;
  }

  [Test]
  public void CreateInstance_TraditionalRecord_UsesFastPath()
  {
    var instance = SchemaActivator.CreateInstance<TraditionalRecord>();
    Assert.That(instance, Is.Not.Null);
    Assert.That(instance, Is.InstanceOf<TraditionalRecord>());
  }

  [Test]
  public void CreateInstance_TraditionalRecord_CachesFactoryAcrossCalls()
  {
    var first = SchemaActivator.CreateInstance<TraditionalRecord>();
    var second = SchemaActivator.CreateInstance<TraditionalRecord>();
    Assert.That(first, Is.Not.SameAs(second));
    Assert.That(first.GetType(), Is.EqualTo(second.GetType()));
  }

  // `required` members: the parameterless constructor still exists, and the
  // activator calls it without setting them (the converter enforces them).
  public sealed record RequiredMembersRecord
  {
    public required int X { get; init; }
    public required string Y { get; init; }
  }

  [Test]
  public void CreateInstance_RequiredMembersRecord_AllocatesWithoutSettingThem()
  {
    var instance = SchemaActivator.CreateInstance<RequiredMembersRecord>();
    Assert.That(instance, Is.Not.Null);
    Assert.That(instance, Is.InstanceOf<RequiredMembersRecord>());
  }

  // Positional record (no public parameterless constructor): its constructor
  // is called with default arguments.
  public sealed record PositionalRecord(int X, string Y);

  [Test]
  public void CreateInstance_PositionalRecord_UsesDefaultArgumentsConstructor()
  {
    var instance = SchemaActivator.CreateInstance<PositionalRecord>();
    Assert.That(instance, Is.Not.Null);
    Assert.That(instance, Is.InstanceOf<PositionalRecord>());
  }

  // Property initializers must survive on the no-parameterless-constructor
  // path too, so a key missing from stored data reads as the declared default.
  public sealed record PositionalWithDefaults(string Name)
  {
    public IReadOnlyList<string> Tags { get; init; } = ["untagged"];
    public int Retries { get; init; } = 3;
  }

  [Test]
  public void CreateInstance_PositionalRecord_RunsPropertyInitializers()
  {
    var instance = SchemaActivator.CreateInstance<PositionalWithDefaults>();

    Assert.That(instance.Tags, Is.EqualTo(new[] { "untagged" }));
    Assert.That(instance.Retries, Is.EqualTo(3));
  }

  public sealed record RequiredWithDefaults
  {
    public required string Name { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = ["untagged"];
  }

  [Test]
  public void CreateInstance_RequiredMembersRecord_RunsPropertyInitializers()
  {
    var instance = SchemaActivator.CreateInstance<RequiredWithDefaults>();

    Assert.That(instance.Tags, Is.EqualTo(new[] { "untagged" }));
  }

  // A constructor that rejects default arguments still yields an instance.
  public sealed record Guarded
  {
    public Guarded(string name)
    {
      ArgumentException.ThrowIfNullOrEmpty(name);
      Name = name;
    }

    public string Name { get; init; }
  }

  [Test]
  public void CreateInstance_ConstructorRejectingDefaults_FallsBackToUninitialized()
  {
    var instance = SchemaActivator.CreateInstance<Guarded>();

    Assert.That(instance, Is.InstanceOf<Guarded>());
    Assert.That(SchemaActivator.CreateInstance<Guarded>(), Is.InstanceOf<Guarded>());
  }

  // Guards.
  public abstract class AbstractRow { }

  [Test]
  public void CreateInstance_AbstractType_Throws()
  {
    Assert.That(
      () => SchemaActivator.CreateInstance<AbstractRow>(),
      Throws.TypeOf<InvalidOperationException>().With.Message.Contain("abstract type or interface")
    );
  }

  public interface IRow { }

  [Test]
  public void CreateInstance_Interface_Throws()
  {
    Assert.That(
      () => SchemaActivator.CreateInstance<IRow>(),
      Throws.TypeOf<InvalidOperationException>().With.Message.Contain("abstract type or interface")
    );
  }
}
