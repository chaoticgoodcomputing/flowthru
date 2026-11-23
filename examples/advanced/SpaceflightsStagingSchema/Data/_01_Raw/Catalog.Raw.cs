using Flowthru.Data.Catalog;
using SpaceflightsStagingSchema.Data._01_Raw.Schemas;

namespace SpaceflightsStagingSchema.Data;

public partial class RawCatalog
{
  /// <summary>Raw company data imported from external sources.</summary>
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("Companies")
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv"))
    );

  /// <summary>Raw review data imported from external sources.</summary>
  public IItem<IEnumerable<ReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("Reviews")
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/reviews.csv"))
    );

  /// <summary>Raw shuttle data imported from external sources.</summary>
  public IItem<IEnumerable<ShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("Shuttles")
        .Bind(b => b.Excel().AtPath("_01_Raw/Datasets/shuttles.xlsx").WithSheet("Sheet1"))
    );
}
