using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="IStorageMediumFactory{TMedium}"/> must satisfy. The
/// factory turns a medium description into the live medium; the description
/// alone says where the data is, so the live medium reads exactly that data,
/// and building it touches nothing.
/// </summary>
/// <remarks>
/// A subclass supplies the factory, a description per name (different names,
/// different places), a way to <see cref="Seed"/> bytes at a described place
/// behind the factory's back, and a count of the backend operations it has
/// seen, so the kit can check that <see cref="IStorageMediumFactory{TMedium}.Create"/>
/// does no I/O.
/// </remarks>
[LawsFor(typeof(IStorageMediumFactory<>))]
public abstract class IStorageMediumFactoryLaws<TMedium>
  where TMedium : Medium<TMedium>
{
  /// <summary>Build the factory under test.</summary>
  protected abstract IStorageMediumFactory<TMedium> CreateFactory();

  /// <summary>A description of a place named <paramref name="name"/>; different names, different places.</summary>
  protected abstract TMedium CreateDescription(string name);

  /// <summary>Put <paramref name="bytes"/> at the place <paramref name="description"/> names.</summary>
  protected abstract Task Seed(TMedium description, byte[] bytes);

  /// <summary>How many operations the backend has served so far.</summary>
  protected abstract int BackendOperations();

  private static async Task<byte[]> Read(IStorageMedium medium)
  {
    var result = await medium.ReadStream().Run();
    Assert.That(result, Is.InstanceOf<EffResult<Stream>.Success>(), () => $"Read failed: {result}");
    await using var stream = ((EffResult<Stream>.Success)result).Value;
    using var copy = new MemoryStream();
    await stream.CopyToAsync(copy);
    return copy.ToArray();
  }

  private static async Task<bool> Exists(IStorageMedium medium)
  {
    var result = await medium.Exists().Run();
    Assert.That(result, Is.InstanceOf<EffResult<bool>.Success>(), () => $"Exists failed: {result}");
    return ((EffResult<bool>.Success)result).Value;
  }

  /// <summary>
  /// Building a live medium does no I/O: catalogs build media while they
  /// describe a flow, before anything may touch the backend.
  /// </summary>
  [Test]
  public void CreateDoesNoIoLaw()
  {
    var factory = CreateFactory();
    var before = BackendOperations();

    var medium = factory.Create(CreateDescription("untouched"));

    Assert.That(medium, Is.Not.Null);
    Assert.That(BackendOperations(), Is.EqualTo(before), "Create must not touch the backend.");
  }

  /// <summary>The live medium reads the bytes at the described place.</summary>
  [Test]
  public async Task ReadsTheDescribedDataLaw()
  {
    var description = CreateDescription("seeded");
    var payload = new byte[] { 1, 2, 3, 5, 8, 13 };
    await Seed(description, payload);

    Assert.That(await Read(CreateFactory().Create(description)), Is.EqualTo(payload));
  }

  /// <summary>Different descriptions build media over different data.</summary>
  [Test]
  public async Task DistinctDescriptionsReadDistinctDataLaw()
  {
    var first = CreateDescription("first");
    var second = CreateDescription("second");
    await Seed(first, [1, 1, 1]);
    await Seed(second, [2, 2]);
    var factory = CreateFactory();

    Assert.That(await Read(factory.Create(first)), Is.EqualTo(new byte[] { 1, 1, 1 }));
    Assert.That(await Read(factory.Create(second)), Is.EqualTo(new byte[] { 2, 2 }));
  }

  /// <summary>The live medium's <c>Exists</c> agrees with whether the described place holds data.</summary>
  [Test]
  public async Task ExistsAgreesWithTheDescribedPlaceLaw()
  {
    var factory = CreateFactory();
    var absent = CreateDescription("absent");
    var present = CreateDescription("present");
    await Seed(present, [42]);

    Assert.That(await Exists(factory.Create(absent)), Is.False, "Nothing was seeded there.");
    Assert.That(await Exists(factory.Create(present)), Is.True, "Data was seeded there.");
  }

  /// <summary>Building twice from one description gives media over the same data.</summary>
  [Test]
  public async Task CreateIsRepeatableLaw()
  {
    var description = CreateDescription("again");
    var payload = new byte[] { 9, 9, 7 };
    await Seed(description, payload);
    var factory = CreateFactory();

    Assert.That(await Read(factory.Create(description)), Is.EqualTo(payload));
    Assert.That(await Read(factory.Create(description)), Is.EqualTo(payload));
  }
}
