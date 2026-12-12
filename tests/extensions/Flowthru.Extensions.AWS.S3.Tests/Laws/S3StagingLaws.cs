using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.S3;
using Flowthru.Extensions.AWS.S3.Tests.Backends;
using Flowthru.Extensions.AWS.S3.Tests.Support;
using Flowthru.Hosting;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.AWS.S3.Tests.Laws;

/// <summary>
/// Runs <see cref="IStageableBindingLaws{T}"/> against <see cref="S3Medium"/>,
/// whose factory comes from <c>UseLocalS3</c> over the scratch directory: an
/// object stages at the same name under <c>.staging/</c> beside it, and the
/// two pair in place.
/// </summary>
[LawsSubject(typeof(S3Medium))]
[TestFixture]
[Category("AwsS3")]
[Category("Laws")]
public class S3MediumStageableLaws : IStageableBindingLaws<IEnumerable<S3Order>>
{
  private ServiceProvider? _services;
  private string? _servicesRoot;

  [TearDown]
  public void DisposeServices()
  {
    _services?.Dispose();
    _services = null;
  }

  protected override IBinding<IEnumerable<S3Order>> CreateBinding() =>
    Item.Of<IEnumerable<S3Order>>("Orders")
      .Bind(b => b.Json().OnS3("demo").At("raw/orders.json"))
      .Binding!;

  protected override BindingContext Context
  {
    get
    {
      if (_services is null || _servicesRoot != Scratch)
      {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddFlowthru(b => b.UseLocalS3(Scratch));
        _services = services.BuildServiceProvider();
        _servicesRoot = Scratch;
      }
      return new BindingContext(services: _services).ForItem("Orders");
    }
  }
}

/// <summary>
/// Runs <see cref="IInPlacePublishBindingLaws"/> against <see cref="S3Medium"/>,
/// whose factory comes from <c>UseLocalS3</c> over the scratch directory.
/// </summary>
[LawsSubject(typeof(S3Medium))]
[TestFixture]
[Category("AwsS3")]
[Category("Laws")]
public class S3MediumInPlacePublishLaws : IInPlacePublishBindingLaws
{
  private ServiceProvider? _services;
  private string? _servicesRoot;

  [TearDown]
  public void DisposeServices()
  {
    _services?.Dispose();
    _services = null;
  }

  protected override IInPlacePublishBinding CreateBinding()
  {
    var binding = Item.Of<IEnumerable<S3Order>>("Orders")
      .Bind(b => b.Json().OnS3("demo").At("raw/orders.json"))
      .Binding!;
    return (IInPlacePublishBinding)
      ((IBinding<IEnumerable<S3Order>, object, object>)binding).MediumPart;
  }

  protected override BindingContext Context
  {
    get
    {
      if (_services is null || _servicesRoot != Scratch)
      {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddFlowthru(b => b.UseLocalS3(Scratch));
        _services = services.BuildServiceProvider();
        _servicesRoot = Scratch;
      }
      return new BindingContext(services: _services).ForItem("Orders");
    }
  }
}

/// <summary>
/// Runs <see cref="ISupportsInPlacePublishLaws"/> against
/// <see cref="S3StorageMedium"/>: a server-side copy, then the staging object
/// is deleted. Over the offline gateway always, and over a live bucket (S3 or
/// MinIO) when one is configured.
/// </summary>
[LawsSubject(typeof(S3StorageMedium))]
[TestFixture(typeof(LocalFileS3Backend))]
[TestFixture(typeof(LiveS3Backend))]
[Category("AwsS3")]
[Category("Laws")]
public sealed class S3InPlacePublishLaws<TBackend> : ISupportsInPlacePublishLaws
  where TBackend : IS3GatewayBackend, new()
{
  private TBackend _backend = default!;
  private S3GatewayContext _context = null!;

  [OneTimeSetUp]
  public async Task GateAndInitialiseBackend()
  {
    _backend = new TBackend();
    foreach (var capability in _backend.RequiredCapabilities)
      Assume.That(capability.IsAvailable(), $"[{capability.Name}] {capability.MissingMessage}");
    await _backend.InitializeAsync();
  }

  [OneTimeTearDown]
  public async Task ReleaseBackendResources()
  {
    if (_backend is not null)
      await _backend.Cleanup();
  }

  [SetUp]
  public void FreshContext() => _context = _backend.CreateResource();

  protected override ISupportsInPlacePublish CreateStore(string name) =>
    new S3StorageMedium(_context.Gateway, _context.Bucket, _context.Key($"data/{name}.bin"));

  protected override ISupportsInPlacePublish CreateStaging(string name) =>
    new S3StorageMedium(
      _context.Gateway,
      _context.Bucket,
      _context.Key($"data/.staging/{name}.bin")
    );
}
