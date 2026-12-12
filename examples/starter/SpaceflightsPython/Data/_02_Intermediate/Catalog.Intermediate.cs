using Flowthru.Data.Catalog;
using SpaceflightsPython.Data._02_Intermediate.Schemas;

namespace SpaceflightsPython.Data;

public partial class Catalog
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
