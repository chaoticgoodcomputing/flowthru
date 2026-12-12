using Flowthru.Data.Catalog;
using SpaceflightsDistributed.DataProcessing.Data._02_Intermediate.Schemas;

namespace SpaceflightsDistributed.DataProcessing.Data;

public partial class DataProcessingCatalog
{
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
        .Bind(b =>
          b.Parquet()
            .OnLocal(LocalRoot.Data)
            .At("_02_Intermediate/Datasets/preprocessed_companies.parquet")
        )
    );

  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
        .Bind(b =>
          b.Parquet()
            .OnLocal(LocalRoot.Data)
            .At("_02_Intermediate/Datasets/preprocessed_shuttles.parquet")
        )
    );
}
