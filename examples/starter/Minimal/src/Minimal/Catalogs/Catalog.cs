using Flowthru.Data.Catalog;
using Minimal.Catalogs.Schemas;

namespace Minimal.Catalogs;

/// <summary>
/// Data catalog providing access to all datasets in the pipeline.
/// </summary>
/// <remarks>
/// Each item says where it's stored with <c>.Bind(b =&gt; …)</c>. A local
/// item names its root (<c>.OnLocal(LocalRoot.Data).At(…)</c>), and
/// <c>Program.cs</c> binds that root to a directory with <c>BindRoot(…)</c>,
/// so the catalog takes no constructor arguments.
/// </remarks>
public partial class Catalog : CatalogAbstract
{
  /// <summary>
  /// Raw name data imported from CSV file.
  /// </summary>
  public IItem<IEnumerable<NameSchema>> Names =>
    Declare(
      Item.Of<IEnumerable<NameSchema>>("Names")
        .CheckConformsToSchema()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("names.csv"))
    );

  /// <summary>
  /// Greetings with "Hello" prefix.
  /// </summary>
  public IItem<IEnumerable<GreetingSchema>> HelloGreetings =>
    Declare(
      Item.Of<IEnumerable<GreetingSchema>>("HelloGreetings")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("hello_greetings.csv"))
    );

  /// <summary>
  /// Farewell greetings with "Goodbye" prefix.
  /// </summary>
  public IItem<IEnumerable<GoodbyeSchema>> Goodbyes =>
    Declare(
      Item.Of<IEnumerable<GoodbyeSchema>>("Goodbyes")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("goodbyes.csv"))
    );

  /// <summary>
  /// Farewell greetings with "So long" prefix.
  /// </summary>
  public IItem<IEnumerable<SoLongSchema>> SoLongs =>
    Declare(
      Item.Of<IEnumerable<SoLongSchema>>("SoLongs")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("solongs.csv"))
    );
}
