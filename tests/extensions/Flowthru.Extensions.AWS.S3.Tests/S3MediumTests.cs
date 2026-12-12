using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.S3;
using Flowthru.Data.Storage.S3.Local;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.AWS.S3.Tests;

/// <summary>
/// <c>b.Format().OnS3(bucket).At(key)</c>: an inspectable location whose
/// capabilities are typed (writable, byte-addressable, not staging), and whose
/// live medium comes from what <c>UseS3()</c> registered.
/// </summary>
[TestFixture]
[Category("AwsS3")]
public class S3MediumTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-s3-medium-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  private static FileBinding<IEnumerable<S3Order>, JsonArrayFormat<S3Order>, S3Medium> Orders(
    string bucket = "lake",
    string key = "raw/orders.json"
  ) =>
    (FileBinding<IEnumerable<S3Order>, JsonArrayFormat<S3Order>, S3Medium>)
      Item.Of<IEnumerable<S3Order>>("Orders").Bind(b => b.Json().OnS3(bucket).At(key)).Binding!;

  private static ServiceProvider Host(Action<IFlowthruBuilder> configure)
  {
    var services = new ServiceCollection();
    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
    services.AddFlowthru(configure);
    return services.BuildServiceProvider();
  }

  // ── description ───────────────────────────────────────────────────────────

  [Test]
  public void Description_NamesTheBucketAndKey_WithoutIO()
  {
    var binding = Orders();

    Assert.That(binding.MediumPart.Location, Is.EqualTo("s3://lake/raw/orders.json"));
    Assert.That(
      binding.Values,
      Is.EquivalentTo(
        new Dictionary<string, string> { ["Bucket"] = "lake", ["Key"] = "raw/orders.json" }
      )
    );
  }

  [Test]
  public void Configuration_RepointsTheBucketAndKey()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Orders:Bucket"] = "staging",
          ["Flowthru:Catalog:Orders:Key"] = "orders.json",
        }
      )
      .Build();

    var resolved =
      (FileBinding<IEnumerable<S3Order>, JsonArrayFormat<S3Order>, S3Medium>)
        new BindingContext(configuration: configuration).WithRoot(LocalRoot.Data, "/data-root").Resolve(
          "Orders",
          Orders()
        );

    Assert.That(resolved.MediumPart, Is.EqualTo(new S3Medium("staging", "orders.json")));
  }

  [TestCase("", "key")]
  [TestCase("bucket", " ")]
  public void ABlankBucketOrKey_Throws(string bucket, string key)
  {
    Assert.That(() => Orders(bucket, key), Throws.ArgumentException);
  }

  [Test]
  public void AConfiguredBlankKey_NamesTheKey()
  {
    Assert.That(
      () => Orders().MediumPart.WithValues(new Dictionary<string, string> { ["Key"] = "" }),
      Throws.InvalidOperationException.With.Message.Contain("'Key'")
    );
  }

  // ── capabilities ──────────────────────────────────────────────────────────

  [Test]
  public void AnObject_IsWritableAndByteAddressable_ButCantStage()
  {
    Assert.That(typeof(IWritableMedium).IsAssignableFrom(typeof(S3Medium)));
    Assert.That(typeof(IByteAddressableBinding).IsAssignableFrom(typeof(S3Medium)));
    Assert.That(typeof(IStagingMedium).IsAssignableFrom(typeof(S3Medium)), Is.False);
  }

  // ── the live medium ───────────────────────────────────────────────────────

  [Test]
  public async Task UseLocalS3_BuildsTheObjectsMedium_UnderBucketAndKey()
  {
    using var sp = Host(b => b.UseLocalS3(_root));
    var context = new BindingContext(services: sp).ForItem("Orders");

    var medium = Orders("my.bucket", "nested/path/orders.json").MediumPart.CreateMedium(context);
    using (var input = new MemoryStream([7]))
      await medium.WriteStream(input).Run();

    Assert.That(medium, Is.InstanceOf<S3StorageMedium>());
    Assert.That(File.Exists(Path.Combine(_root, "my.bucket", "nested", "path", "orders.json")));
  }

  [Test]
  public void UseS3_WithTheAwsGateway_BuildsAnS3Medium()
  {
    using var sp = Host(b => b.UseS3(s3 => s3.Region = "us-east-1"));

    var medium = Orders().MediumPart.CreateMedium(new BindingContext(services: sp));

    Assert.That(medium, Is.InstanceOf<S3StorageMedium>());
  }

  [Test]
  public async Task TheByteLocation_ComesFromTheGateway()
  {
    using var sp = Host(b => b.UseLocalS3(_root));

    var located = await Orders()
      .MediumPart.CreateByteLocation(new BindingContext(services: sp))
      .LocateBytes()
      .Run();

    var location = ((EffResult<ByteLocation>.Success)located).Value;
    Assert.That(location, Is.InstanceOf<ByteLocation.LocalFile>());
    Assert.That(
      ((ByteLocation.LocalFile)location).Path,
      Is.EqualTo(Path.Combine(_root, "lake", "raw", "orders.json"))
    );
  }

  [Test]
  public void WithoutUseS3_TheItemFails_NamingTheRegistration()
  {
    using var sp = Host(_ => { });

    Assert.That(
      () => Orders().CreateAdapter(new BindingContext(services: sp).ForItem("Orders")),
      Throws
        .InvalidOperationException.With.Message.Contain("UseS3()")
        .And.Message.Contain("'Orders'")
    );
  }
}
