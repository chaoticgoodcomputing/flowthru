using Flowthru.Data.Catalog;
using Flowthru.Hosting;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.AWS.S3.Tests.Laws;

/// <summary>
/// Runs <see cref="IByteAddressableBindingLaws"/> against <see cref="S3Medium"/>,
/// with its factory from <c>UseLocalS3</c> so objects live under the scratch
/// directory.
/// </summary>
[LawsSubject(typeof(S3Medium))]
[TestFixture]
[Category("AwsS3")]
public class S3MediumByteAddressableLaws : IByteAddressableBindingLaws
{
  private ServiceProvider _services = null!;

  protected override void OnScratchCreated()
  {
    var services = new ServiceCollection();
    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
    services.AddFlowthru(b => b.UseLocalS3(Scratch));
    _services = services.BuildServiceProvider();
  }

  protected override void OnScratchDeleting() => _services.Dispose();

  protected override BindingContext Context =>
    new BindingContext(services: _services).ForItem("Bytes");

  protected override IByteAddressableBinding CreateBinding(string name) =>
    new S3Medium("laws", $"data/{name}.bin");
}
