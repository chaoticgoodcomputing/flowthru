using Flowthru.Data.Catalog;
using Spaceflights.Data._02_Intermediate.Schemas;

namespace Spaceflights.Data;

public partial class Catalog
{
  /// <summary>Preprocessed company data with validated and strongly-typed fields.</summary>
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
        .Bind(b =>
          b.Parquet()
            .OnLocal(LocalRoot.Data)
            .At("_02_Intermediate/Datasets/preprocessed_companies.parquet")
        )
    );

  /// <summary>Preprocessed shuttle data with validated and strongly-typed fields.</summary>
  #region docs:item-parquet
  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
        .Bind(b =>
          b.Parquet()
            .OnLocal(LocalRoot.Data)
            .At("_02_Intermediate/Datasets/preprocessed_shuttles.parquet")
        )
    );
  #endregion
}
