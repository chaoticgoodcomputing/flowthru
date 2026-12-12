using Flowthru.Data.Storage.Sheets;
using Flowthru.Extensions.Google.Sheets.Tests.Support;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.Google.Sheets.Tests.Backends;

/// <summary>
/// Offline backend for <see cref="Contract.SheetsGatewayLaws{TBackend}"/> that
/// puts <see cref="RetryingSheetsGateway"/> in front of
/// <see cref="OfflineSheetsBackend"/>'s gateway: the decorator keeps the
/// gateway contract when nothing fails transiently.
/// </summary>
public sealed class RetryingOfflineSheetsBackend : ISheetsGatewayBackend
{
  private readonly OfflineSheetsBackend _inner = new();

  public IReadOnlyList<TestCapability> RequiredCapabilities => _inner.RequiredCapabilities;

  public Task InitializeAsync() => _inner.InitializeAsync();

  public SheetsGatewayContext CreateResource()
  {
    var resource = _inner.CreateResource();
    return resource with { Gateway = new RetryingSheetsGateway(resource.Gateway) };
  }

  public Task Cleanup() => _inner.Cleanup();
}
