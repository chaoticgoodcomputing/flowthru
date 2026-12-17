using Flowthru.Data.Catalog;
using SpaceflightsEFCore.Catalogs._03_Primary.Schemas;

namespace SpaceflightsEFCore.Catalogs;

/// <summary>
/// Primary data layer: Domain model data.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        .CheckWriteTarget()
        .Bind(b =>
          b.Using<SpaceflightsDbContext>().EFCoreTable().WithQuery(q => q.OrderBy(r => r.ShuttleId))
        )
    );
}
