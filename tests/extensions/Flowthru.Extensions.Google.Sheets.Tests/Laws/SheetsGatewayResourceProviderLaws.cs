using Flowthru.Data.Storage.Sheets;
using Flowthru.Data.Storage.Sheets.Local;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;
using Google.Apis.Sheets.v4;

namespace Flowthru.Extensions.Google.Sheets.Tests.Laws;

/// <summary>
/// Runs <see cref="IFlowResourceProviderLaws"/> against a
/// <see cref="SheetsServiceGateway"/> built from a client factory: its
/// resource is the run's client. No request is sent.
/// </summary>
[LawsSubject(typeof(SheetsServiceGateway))]
[TestFixture]
public class SheetsServiceGatewayLaws : IFlowResourceProviderLaws
{
  protected override bool HasResource => true;

  protected override IFlowResourceProvider CreateProvider() =>
    new SheetsServiceGateway(() => new SheetsService());
}

/// <summary>
/// Runs <see cref="IFlowResourceProviderLaws"/> against a
/// <see cref="SheetsServiceGateway"/> given a client: the host owns that
/// client, so the gateway has no resource.
/// </summary>
[LawsSubject(typeof(SheetsServiceGateway))]
[TestFixture]
public class SheetsServiceGatewayWithAClientLaws : IFlowResourceProviderLaws
{
  private readonly List<SheetsService> _clients = [];

  protected override bool HasResource => false;

  [TearDown]
  public void DisposeClients()
  {
    foreach (var client in _clients)
      client.Dispose();
    _clients.Clear();
  }

  protected override IFlowResourceProvider CreateProvider()
  {
    var client = new SheetsService();
    _clients.Add(client);
    return new SheetsServiceGateway(client);
  }
}

/// <summary>
/// Runs <see cref="IFlowResourceProviderLaws"/> against a
/// <see cref="RetryingSheetsGateway"/>, which hands out its inner gateway's
/// resource.
/// </summary>
[LawsSubject(typeof(RetryingSheetsGateway))]
[TestFixture]
public class RetryingSheetsGatewayLaws : IFlowResourceProviderLaws
{
  protected override bool HasResource => true;

  protected override IFlowResourceProvider CreateProvider() =>
    new RetryingSheetsGateway(new SheetsServiceGateway(() => new SheetsService()));
}

/// <summary>
/// Runs <see cref="IFlowResourceProviderLaws"/> against a
/// <see cref="JsonFileSheetsGateway"/>: a local file needs no resource.
/// </summary>
[LawsSubject(typeof(JsonFileSheetsGateway))]
[TestFixture]
public class JsonFileSheetsGatewayLaws : IFlowResourceProviderLaws
{
  protected override bool HasResource => false;

  protected override IFlowResourceProvider CreateProvider() =>
    new JsonFileSheetsGateway(
      Path.Combine(Path.GetTempPath(), $"flowthru-sheets-laws-{Guid.NewGuid():N}.json")
    );
}
