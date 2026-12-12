using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Mermaid;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Diagnostics;

namespace Flowthru.Extensions.Metadata.Mermaid.Tests.Laws;

/// <summary>Runs <see cref="IMetadataProviderLaws"/> against <see cref="MermaidMetadataProvider"/>.</summary>
[LawsSubject(typeof(MermaidMetadataProvider))]
[TestFixture]
public class MermaidMetadataProviderLaws : IMetadataProviderLaws
{
  protected override IMetadataProvider CreateProvider() =>
    new MermaidMetadataProviderBuilder().WithOutputDirectory(Scratch).Build();

  // Its output directory is a file, so it can't be made.
  protected override IMetadataProvider? CreateFailingProvider() =>
    new MermaidMetadataProviderBuilder().WithOutputDirectory(AFile()).Build();

  private string AFile()
  {
    var path = Path.Combine(Scratch, "not-a-directory");
    File.WriteAllText(path, "");
    return path;
  }
}

/// <summary>Runs <see cref="IPostRunMetadataProviderLaws"/> against <see cref="MermaidMetadataProvider"/>.</summary>
[LawsSubject(typeof(MermaidMetadataProvider))]
[TestFixture]
public class MermaidPostRunMetadataProviderLaws : IPostRunMetadataProviderLaws
{
  protected override IPostRunMetadataProvider CreateProvider() =>
    new MermaidMetadataProviderBuilder().WithOutputDirectory(Scratch).Build();

  // Its output directory is a file, so it can't be made.
  protected override IPostRunMetadataProvider? CreateFailingProvider() =>
    new MermaidMetadataProviderBuilder().WithOutputDirectory(AFile()).Build();

  private string AFile()
  {
    var path = Path.Combine(Scratch, "not-a-directory");
    File.WriteAllText(path, "");
    return path;
  }
}
