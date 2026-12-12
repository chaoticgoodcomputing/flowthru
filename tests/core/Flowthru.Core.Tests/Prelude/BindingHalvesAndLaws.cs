using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Core.Tests.Prelude;

/// <summary>
/// Runs <see cref="IAndLaws"/> against Core's binding halves: the binary,
/// text, JSON and JSON-array formats, the local medium, and the directory
/// store.
/// </summary>
[LawsSubject(typeof(BinaryFormat))]
[LawsSubject(typeof(TextFormat))]
[LawsSubject(typeof(JsonFormat<>))]
[LawsSubject(typeof(JsonArrayFormat<>))]
[LawsSubject(typeof(LocalMedium))]
[LawsSubject(typeof(DirectoryBinding<>))]
[TestFixtureSource(nameof(Subjects))]
public class BindingHalvesAndLaws(string subject) : IAndLaws
{
  private static readonly Dictionary<string, Func<object>> Factories =
    new()
    {
      ["BinaryFormat"] = () =>
        FormatHalf(
          Item.Of<byte[]>("Blob")
            .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("blob.bin"))
            .Binding!
        ),
      ["TextFormat"] = () =>
        FormatHalf(
          Item.Of<string>("Notes")
            .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("notes.txt"))
            .Binding!
        ),
      ["JsonFormat"] = () =>
        FormatHalf(
          Item.Of<JsonExtSingletonRow>("Row")
            .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("row.json"))
            .Binding!
        ),
      ["JsonArrayFormat"] = () =>
        FormatHalf(
          Item.Of<IEnumerable<JsonExtArrayRow>>("Rows")
            .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("rows.json"))
            .Binding!
        ),
      ["LocalMedium"] = () =>
        MediumHalf(
          Item.Of<string>("Notes")
            .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("notes.txt"))
            .Binding!
        ),
      ["DirectoryBinding"] = () =>
        Item.Of<DirectoryOf<JsonExtSingletonRow>>("Docs")
          .Bind(b => b.Directory(f => f.Json()).OnLocal(LocalRoot.Data).At("docs"))
          .Binding!,
    };

  public static IEnumerable<string> Subjects => Factories.Keys;

  protected override object CreateSubject() => Factories[subject]();
}
