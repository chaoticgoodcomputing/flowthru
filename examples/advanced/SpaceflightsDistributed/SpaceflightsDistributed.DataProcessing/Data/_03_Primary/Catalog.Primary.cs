using Flowthru.Data.Catalog;
using SpaceflightsDistributed.DataProcessing.Data._03_Primary.Schemas;

namespace SpaceflightsDistributed.DataProcessing.Data;

public partial class DataProcessingCatalog
{
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/model_input_table.parquet")
        )
    );
}
