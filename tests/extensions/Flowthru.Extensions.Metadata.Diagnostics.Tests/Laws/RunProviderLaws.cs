using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Run;
using Flowthru.Extensions.Metadata.Diagnostics.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Diagnostics;

namespace Flowthru.Extensions.Metadata.Diagnostics.Tests.Laws;

/// <summary>Runs <see cref="IPostRunMetadataProviderLaws"/> against <see cref="StepTimingProvider"/>.</summary>
[LawsSubject(typeof(StepTimingProvider))]
[TestFixture]
public class StepTimingProviderLaws : IPostRunMetadataProviderLaws
{
  protected override IPostRunMetadataProvider CreateProvider() =>
    new StepTimingProvider(new StepTimingOptions(), new RecordingLogger());
}

/// <summary>Runs <see cref="IPostRunMetadataProviderLaws"/> against <see cref="RunSummaryProvider"/>.</summary>
[LawsSubject(typeof(RunSummaryProvider))]
[TestFixture]
public class RunSummaryProviderLaws : IPostRunMetadataProviderLaws
{
  protected override IPostRunMetadataProvider CreateProvider() =>
    new RunSummaryProvider(new RunSummaryOptions(), new RecordingLogger());
}

/// <summary>
/// Runs <see cref="IPostRunMetadataProviderLaws"/> against
/// <see cref="OutputExistenceProvider"/>, reporting every output, missing or not.
/// </summary>
[LawsSubject(typeof(OutputExistenceProvider))]
[TestFixture]
public class OutputExistenceProviderLaws : IPostRunMetadataProviderLaws
{
  protected override IPostRunMetadataProvider CreateProvider() =>
    new OutputExistenceProvider(
      new OutputExistenceOptions { ReportMissingOnly = false },
      new RecordingLogger()
    );
}

/// <summary>
/// Runs <see cref="IPostRunMetadataProviderLaws"/> against
/// <see cref="RowCountProvider"/>, counting inputs and outputs.
/// </summary>
[LawsSubject(typeof(RowCountProvider))]
[TestFixture]
public class RowCountProviderLaws : IPostRunMetadataProviderLaws
{
  protected override IPostRunMetadataProvider CreateProvider() =>
    new RowCountProvider(
      new RowCountOptions { IncludeInputs = true, IncludeOutputs = true },
      new RecordingLogger()
    );
}
