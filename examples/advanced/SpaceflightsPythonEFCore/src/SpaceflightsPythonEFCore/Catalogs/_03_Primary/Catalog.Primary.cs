using Flowthru.Data.Catalog;
using SpaceflightsPythonEFCore.Catalogs._03_Primary.Schemas;

namespace SpaceflightsPythonEFCore.Catalogs;

/// <summary>
/// Primary data layer: Joined model input table.
/// Written by the C# DataProcessing pipeline and read by the Python DataScience pipeline.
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
