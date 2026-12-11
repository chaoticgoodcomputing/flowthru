using Flowthru.Data.Catalog;
using SpaceflightsDistributed.DataProcessing.Data._01_Raw.Schemas;

namespace SpaceflightsDistributed.DataProcessing.Data;

public partial class DataProcessingCatalog
{
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("Companies")
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv"))
    );

  public IItem<IEnumerable<ReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("Reviews")
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/reviews.csv"))
    );

  public IItem<IEnumerable<ShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("Shuttles")
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Excel().WithSheet("Sheet1").AtPath("_01_Raw/Datasets/shuttles.xlsx"))
    );
}
