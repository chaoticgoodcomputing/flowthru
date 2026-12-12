using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Diagnostics;

namespace Flowthru.Extensions.Metadata.Json.Tests.Laws;

/// <summary>Runs <see cref="IMetadataProviderLaws"/> against <see cref="JsonMetadataProvider"/>.</summary>
[LawsSubject(typeof(JsonMetadataProvider))]
[TestFixture]
public class JsonMetadataProviderLaws : IMetadataProviderLaws
{
  protected override IMetadataProvider CreateProvider() =>
    new JsonMetadataProviderBuilder().WithOutputDirectory(Scratch).Build();

  // Its output directory is a file, so it can't be made.
  protected override IMetadataProvider? CreateFailingProvider() =>
    new JsonMetadataProviderBuilder().WithOutputDirectory(AFile()).Build();

  private string AFile()
  {
    var path = Path.Combine(Scratch, "not-a-directory");
    File.WriteAllText(path, "");
    return path;
  }
}

/// <summary>Runs <see cref="IPostRunMetadataProviderLaws"/> against <see cref="JsonMetadataProvider"/>.</summary>
[LawsSubject(typeof(JsonMetadataProvider))]
[TestFixture]
public class JsonPostRunMetadataProviderLaws : IPostRunMetadataProviderLaws
{
  protected override IPostRunMetadataProvider CreateProvider() =>
    new JsonMetadataProviderBuilder().WithOutputDirectory(Scratch).Build();

  // Its output directory is a file, so it can't be made.
  protected override IPostRunMetadataProvider? CreateFailingProvider() =>
    new JsonMetadataProviderBuilder().WithOutputDirectory(AFile()).Build();

  private string AFile()
  {
    var path = Path.Combine(Scratch, "not-a-directory");
    File.WriteAllText(path, "");
    return path;
  }
}
