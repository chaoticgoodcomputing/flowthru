using Flowthru.Data.Catalog;
using Microsoft.Extensions.Configuration;

namespace MnistDistributed.Data;

/// <summary>
/// Catalog for the MnistDistributed example. Two items only — the
/// training config (singleton, configuration-bound) and the trained
/// model (binary blob, on-disk file).
/// </summary>
public partial class Catalog : CatalogAbstract
{
  private readonly IConfiguration _configuration;

  public Catalog(IConfiguration configuration)
  {
    _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
  }
}
