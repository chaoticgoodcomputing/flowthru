using Flowthru.Data.Storage;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Core.Tests.Storage;

/// <summary>
/// Runs <see cref="ISupportsInPlacePublishLaws"/> against
/// <see cref="FileStorageMedium"/>, staging in a hidden directory beside the
/// published file as a derived local staging item does.
/// </summary>
[LawsSubject(typeof(FileStorageMedium))]
[TestFixture]
public class FileStorageMediumInPlacePublishLaws : ISupportsInPlacePublishLaws
{
  protected override ISupportsInPlacePublish CreateStore(string name) =>
    new FileStorageMedium(Path.Combine(Scratch, "data", $"{name}.bin"));

  protected override ISupportsInPlacePublish CreateStaging(string name) =>
    new FileStorageMedium(Path.Combine(Scratch, "data", ".staging", $"{name}.bin"));
}
