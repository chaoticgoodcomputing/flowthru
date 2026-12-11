using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="IDeletableBinding"/> (the capability behind
/// <c>.Transient()</c>) must satisfy: building the delete touches nothing,
/// it says it can delete, and running it removes what the same binding's
/// adapter stored, so the item no longer exists. Deleting where nothing is
/// stored succeeds.
/// </summary>
/// <remarks>
/// A subclass builds a whole binding with <see cref="CreateBinding"/>, whose
/// medium half (or store) is the <see cref="IDeletableBinding"/> under test,
/// describing a place under <see cref="Scratch"/> that holds nothing yet, and
/// gives a <see cref="Sample"/> value to store. A binding that needs services
/// overrides <see cref="Context"/>. The delete's own behavior is
/// <see cref="ISupportsDelete"/>'s, covered by its kit.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
[LawsFor(typeof(IDeletableBinding))]
public abstract class IDeletableBindingLaws<T>
  where T : notnull
{
  /// <summary>An empty directory, fresh per test, that the binding may name.</summary>
  protected string Scratch { get; private set; } = null!;

  [SetUp]
  public void CreateScratch()
  {
    Scratch = Path.Combine(Path.GetTempPath(), $"flowthru-deletable-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Scratch);
  }

  [TearDown]
  public void DeleteScratch()
  {
    if (Directory.Exists(Scratch))
      Directory.Delete(Scratch, recursive: true);
  }

  /// <summary>
  /// The binding under test, describing a place under <see cref="Scratch"/>
  /// that holds nothing yet. Its medium half must be an <see cref="IDeletableBinding"/>.
  /// </summary>
  protected abstract IBinding<T> CreateBinding();

  /// <summary>A value the binding's adapter can store.</summary>
  protected abstract T Sample { get; }

  /// <summary>The resolved context Core hands the binding.</summary>
  protected virtual BindingContext Context => BindingContext.Empty.ForItem("Transient");

  private IDeletableBinding Deletable(IBinding<T> binding) =>
    binding is IBinding<T, object, object> { MediumPart: IDeletableBinding deletable }
      ? deletable
      : throw new InvalidOperationException(
        $"The {binding.Format} binding's medium half isn't an IDeletableBinding."
      );

  /// <summary>Building the delete touches nothing, and it says it can delete.</summary>
  [Test]
  public void BuildsItsDeleteWithoutIoLaw()
  {
    var delete = Deletable(CreateBinding()).CreateDelete(Context);

    Assert.That(delete.CanDelete, Is.True);
    Assert.That(Directory.EnumerateFileSystemEntries(Scratch), Is.Empty);
  }

  /// <summary>The delete removes what the same binding's adapter stored.</summary>
  [Test]
  public async Task DeletesWhatTheAdapterStoredLaw()
  {
    var binding = CreateBinding();
    var adapter = binding.CreateAdapter(Context);
    await Succeeds(adapter.Save(Sample));
    Assert.That(await Succeeds(adapter.Exists()), Is.True, "the adapter stored nothing");

    await Succeeds(Deletable(binding).CreateDelete(Context).Delete());

    Assert.That(await Succeeds(adapter.Exists()), Is.False);
  }

  /// <summary>Deleting where nothing is stored succeeds.</summary>
  [Test]
  public async Task DeletingNothingSucceedsLaw()
  {
    await Succeeds(Deletable(CreateBinding()).CreateDelete(Context).Delete());
  }

  private static async Task<TValue> Succeeds<TValue>(FlowIO<TValue> effect) =>
    await effect.Run() switch
    {
      EffResult<TValue>.Success ok => ok.Value,
      EffResult<TValue>.Failure failed => throw new AssertionException(failed.Error.Message),
    };
}
