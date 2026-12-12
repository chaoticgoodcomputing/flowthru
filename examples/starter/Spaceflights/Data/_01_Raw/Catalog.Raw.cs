#region docs:catalog-raw-all
using Flowthru.Data.Catalog;
using Spaceflights.Data._01_Raw.Schemas;

namespace Spaceflights.Data;

public partial class Catalog
{
  #region docs:catalog-raw-companies
  /// <summary>Raw company data imported from external sources.</summary>
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("Companies")
        .CheckConformsToSchema()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/companies.csv"))
    );
  #endregion

  /// <summary>Raw review data imported from external sources.</summary>
  public IItem<IEnumerable<ReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("Reviews")
        .CheckConformsToSchema()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/reviews.csv"))
    );

  #region docs:item-excel
  /// <summary>Raw shuttle data imported from external sources (Excel).</summary>
  public IItem<IEnumerable<ShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("Shuttles")
        .CheckConformsToSchema()
        .Bind(b =>
          b.Excel().WithSheet("Sheet1").OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/shuttles.xlsx")
        )
    );
  #endregion
}
#endregion
