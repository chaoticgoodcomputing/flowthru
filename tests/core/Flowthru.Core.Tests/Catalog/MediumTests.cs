using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// A medium package's shape: a typed <see cref="Medium{TSelf}"/> description,
/// an entry method on every file format, and a live medium built by the
/// <see cref="IStorageMediumFactory{TMedium}"/> the host registered.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class MediumTests
{
  [Test]
  public void ARemoteMediumsPath_IsNotResolvedAgainstTheDataRoot()
  {
    var context = new BindingContext(dataRoot: "/data-root");
    var binding = Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().OnBucket("lake").At("rows/row.json"))
      .Binding!;

    var resolved = context.Resolve("Row", binding);

    Assert.That(resolved.Values[BindingKeys.Path], Is.EqualTo("rows/row.json"));
  }

  [Test]
  public void ALocalPath_IsStillResolvedAgainstTheDataRoot()
  {
    var context = new BindingContext(dataRoot: "/data-root");
    var binding = Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().AtPath("row.json"))
      .Binding!;

    var resolved = context.Resolve("Row", binding);

    Assert.That(
      resolved.Values[BindingKeys.Path],
      Is.EqualTo(System.IO.Path.Combine("/data-root", "row.json"))
    );
  }

  [Test]
  public void ARemoteMediumsValues_AreOverriddenByConfiguration()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Row:Bucket"] = "staging",
          ["Flowthru:Catalog:Row:Path"] = "elsewhere.json",
        }
      )
      .Build();
    var binding = Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().OnBucket("lake").At("row.json"))
      .Binding!;

    var resolved =
      (FileBinding<JsonExtSingletonRow, JsonFormat<JsonExtSingletonRow>, BucketMedium>)
        new BindingContext(configuration: configuration).Resolve("Row", binding);

    Assert.That(resolved.MediumPart, Is.EqualTo(new BucketMedium("staging", "elsewhere.json")));
  }

  [Test]
  public void TheLiveMedium_ComesFromTheFactoryTheHostRegistered()
  {
    var live = new FileStorageMedium(System.IO.Path.GetTempFileName());
    using var services = new ServiceCollection()
      .AddSingleton<IStorageMediumFactory<BucketMedium>>(new BucketFactory(live))
      .BuildServiceProvider();
    var binding = Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().OnBucket("lake").At("row.json"))
      .Binding!;

    var medium = (
      (FileBinding<JsonExtSingletonRow, JsonFormat<JsonExtSingletonRow>, BucketMedium>)binding
    ).MediumPart.CreateMedium(new BindingContext(services: services).ForItem("Row"));

    Assert.That(medium, Is.SameAs(live));
  }

  [Test]
  public void AMediumWithNoFactoryRegistered_FailsNamingTheRegistration()
  {
    var binding = Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().OnBucket("lake").At("row.json"))
      .Binding!;
    using var services = new ServiceCollection().BuildServiceProvider();

    Assert.That(
      () => binding.CreateAdapter(new BindingContext(services: services).ForItem("Row")),
      Throws
        .InvalidOperationException.With.Message.Contain("UseBuckets()")
        .And.Message.Contain("'Row'")
    );
  }

  [Test]
  public void ALocalFileUri_OpensTheFileAtItsPath()
  {
    var file = Path.Combine(Path.GetTempPath(), "flowthru-medium", "row.json");

    var medium = new LocalMedium(new Uri(file).AbsoluteUri).CreateMedium(BindingContext.Empty);

    Assert.That(((FileStorageMedium)medium).FilePath, Is.EqualTo(file));
  }

  [Test]
  public void TheDirectFactories_OpenOnlyLocalFiles()
  {
    Assert.That(
      () => ItemFactory.Singleton.Json<JsonExtSingletonRow>("Row", "s3://lake/row.json"),
      Throws.InvalidOperationException.With.Message.Contain(".OnS3(")
    );
  }

  private sealed class BucketFactory(IStorageMedium live) : IStorageMediumFactory<BucketMedium>
  {
    public IStorageMedium Create(BucketMedium medium) => live;
  }
}

/// <summary>A medium package's description: a bucket and a path in it.</summary>
public sealed record BucketMedium(string Bucket, string Path) : Medium<BucketMedium>
{
  protected override BucketMedium Self => this;

  public override string Location => $"bucket://{Bucket}/{Path}";

  public override IReadOnlyDictionary<string, string> Values =>
    new Dictionary<string, string> { ["Bucket"] = Bucket, [BindingKeys.Path] = Path };

  public override BucketMedium WithValues(IReadOnlyDictionary<string, string> values) =>
    this with
    {
      Bucket = values.GetValueOrDefault("Bucket", Bucket),
      Path = values.GetValueOrDefault(BindingKeys.Path, Path),
    };

  public override IStorageMedium CreateMedium(BindingContext context) =>
    context
      .RequireService<IStorageMediumFactory<BucketMedium>>("Register it with builder.UseBuckets().")
      .Create(this);
}

/// <summary>A medium package's entry method: <c>b.Json().OnBucket(…).At(…)</c>.</summary>
public static class BucketMediumExtensions
{
  public static BucketLocation<T, TFormat> OnBucket<T, TFormat>(
    this FileFormat<T, TFormat> format,
    string bucket
  )
    where T : notnull
    where TFormat : FileFormat<T, TFormat> => new(format, bucket);
}

public sealed record BucketLocation<T, TFormat>(FileFormat<T, TFormat> Format, string Bucket)
  where T : notnull
  where TFormat : FileFormat<T, TFormat>
{
  public FileBinding<T, TFormat, BucketMedium> At(string path) =>
    Format.On(new BucketMedium(Bucket, path));
}
