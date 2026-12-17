using Flowthru.Data.Catalog;
using SpaceflightsDistributed.DataProcessing.Catalogs._03_Primary.Schemas;

namespace SpaceflightsDistributed.DataProcessing.Catalogs;

public partial class DataProcessingCatalog
{
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("03_Primary/model_input_table.parquet"))
    );
}
