using Flowthru.Data.Catalog;
using Minimal.Data._03_Primary.Schemas;

namespace Minimal.Data;

public partial class Catalog
{
  /// <summary>
  /// Farewell greetings with "Goodbye" prefix.
  /// </summary>
  public IItem<IEnumerable<GoodbyeSchema>> Goodbyes =>
    Declare(
      Item.Of<IEnumerable<GoodbyeSchema>>("Goodbyes")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/goodbyes.csv"))
    );

  /// <summary>
  /// Farewell greetings with "So long" prefix.
  /// </summary>
  public IItem<IEnumerable<SoLongSchema>> SoLongs =>
    Declare(
      Item.Of<IEnumerable<SoLongSchema>>("SoLongs")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/solongs.csv"))
    );
}
