using Flowthru.Data.Catalog;
using SpaceflightsDistributed.DataProcessing.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsDistributed.DataProcessing.Catalogs;

public partial class DataProcessingCatalog
{
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/preprocessed_companies.parquet")
        )
    );

  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/preprocessed_shuttles.parquet")
        )
    );
}
