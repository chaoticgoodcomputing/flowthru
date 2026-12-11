using System.Reflection;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="IByteAddressableBinding"/> (the capability behind
/// <c>.ByteAddressable()</c>) must satisfy: the byte locator it builds says
/// where the described data lives, before anything is written there, the
/// same way every time, and without touching it; and when the binding is a
/// medium, what the live medium writes is at that location.
/// </summary>
/// <remarks>
/// A subclass builds the binding with <see cref="CreateBinding"/>, naming a
/// place under <see cref="Scratch"/> that doesn't exist yet; two different
/// names must describe two different places. A binding that needs services
/// (a remote medium's factory) overrides <see cref="Context"/>.
/// </remarks>
[LawsFor(typeof(IByteAddressableBinding))]
public abstract class IByteAddressableBindingLaws
{
  /// <summary>An empty directory, fresh per test, that the binding may name.</summary>
  protected string Scratch { get; private set; } = null!;

  [SetUp]
  public void CreateScratch()
  {
    Scratch = Path.Combine(Path.GetTempPath(), $"flowthru-bytes-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Scratch);
    OnScratchCreated();
  }

  [TearDown]
  public void DeleteScratch()
  {
    OnScratchDeleting();
    if (Directory.Exists(Scratch))
      Directory.Delete(Scratch, recursive: true);
  }

  /// <summary>Set up anything the binding's context needs, once <see cref="Scratch"/> exists.</summary>
  protected virtual void OnScratchCreated() { }

  /// <summary>Release what <see cref="OnScratchCreated"/> set up.</summary>
  protected virtual void OnScratchDeleting() { }

  /// <summary>
  /// The binding under test, describing a place named <paramref name="name"/>
  /// that holds nothing yet. Different names describe different places.
  /// </summary>
  protected abstract IByteAddressableBinding CreateBinding(string name);

  /// <summary>The resolved context Core hands the binding.</summary>
  protected virtual BindingContext Context => BindingContext.Empty.ForItem("Bytes");

  private async Task<ByteLocation> Locate(IByteAddressableBinding binding)
  {
    var locator = binding.CreateByteLocation(Context);
    Assert.That(locator, Is.Not.Null, "CreateByteLocation must build a locator.");
    var result = await locator.LocateBytes().Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<ByteLocation>.Success>(),
      () => $"LocateBytes must succeed, got {result}."
    );
    return ((EffResult<ByteLocation>.Success)result).Value;
  }

  /// <summary>
  /// The locator says where the bytes live before anything is written
  /// there: an engine writing an output needs the place first. Whether data
  /// exists is <c>Exists()</c>'s question.
  /// </summary>
  [Test]
  public async Task LocatesBeforeAnythingIsWrittenLaw()
  {
    _ = await Locate(CreateBinding("absent"));
  }

  /// <summary>Two locators built from the same description address the same place.</summary>
  [Test]
  public async Task LocatingIsStableLaw()
  {
    var binding = CreateBinding("stable");

    var first = await Locate(binding);
    var second = await Locate(binding);

    Assert.That(Address(second), Is.EqualTo(Address(first)));
  }

  /// <summary>Different descriptions locate different places, so two items never share bytes.</summary>
  [Test]
  public async Task DistinctDescriptionsLocateDistinctPlacesLaw()
  {
    var first = await Locate(CreateBinding("first"));
    var second = await Locate(CreateBinding("second"));

    Assert.That(Address(second), Is.Not.EqualTo(Address(first)));
  }

  /// <summary>
  /// Building a locator and locating write nothing: a binding description
  /// and its capability factories do no I/O on the data.
  /// </summary>
  [Test]
  public async Task LocatingWritesNothingLaw()
  {
    _ = await Locate(CreateBinding("untouched"));

    Assert.That(
      Directory.EnumerateFiles(Scratch, "*", SearchOption.AllDirectories),
      Is.Empty,
      "Locating must not create the data it locates."
    );
  }

  /// <summary>
  /// When the binding is a medium, the bytes its live medium writes are at
  /// the location it reports, so an engine reads exactly what Flowthru wrote.
  /// Checked where the location is a local file the test can read.
  /// </summary>
  [Test]
  public async Task WrittenBytesAreAtTheLocationLaw()
  {
    var binding = CreateBinding("written");
    if (LiveMedium(binding) is not { } medium)
    {
      Assert.Pass("The binding isn't a medium; the medium's own laws cover its writes.");
      return;
    }
    var payload = new byte[] { 7, 3, 1, 4 };
    var written = await medium.WriteStream(new MemoryStream(payload)).Run();
    Assert.That(written, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => $"{written}");

    var location = await Locate(binding);
    if (location is not ByteLocation.LocalFile file)
    {
      Assert.Pass($"The location is remote ({Address(location)}); the test can't read it.");
      return;
    }
    Assert.That(await File.ReadAllBytesAsync(file.Path), Is.EqualTo(payload));
  }

  /// <summary>The binding's live medium, when it is a <see cref="Medium{TSelf}"/>.</summary>
  private IStorageMedium? LiveMedium(IByteAddressableBinding binding)
  {
    for (var t = binding.GetType(); t is not null; t = t.BaseType)
    {
      if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Medium<>))
      {
        try
        {
          return (IStorageMedium?)
            t.GetMethod(nameof(Medium<LocalMedium>.CreateMedium))!.Invoke(binding, [Context]);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
          throw e.InnerException;
        }
      }
    }
    return null;
  }

  private static string Address(ByteLocation location) =>
    location switch
    {
      ByteLocation.LocalFile file => Path.GetFullPath(file.Path),
      ByteLocation.RemoteUri remote => remote.Uri.AbsoluteUri,
      _ => location.ToString(),
    };
}
