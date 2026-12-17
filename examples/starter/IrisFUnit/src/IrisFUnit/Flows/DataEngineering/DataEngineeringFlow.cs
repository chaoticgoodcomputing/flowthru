using Flowthru.Flow;
using IrisFUnit.Catalogs;
using IrisFUnit.Catalogs._01_Raw.Schemas;
using IrisFUnit.Catalogs._04_Feature.Schemas;
using IrisFUnit.Catalogs._05_ModelInput.Schemas;
using IrisFUnit.Flows.DataEngineering.Steps;
using Microsoft.Extensions.Logging;

namespace IrisFUnit.Flows.DataEngineering;

/// <summary>
/// Creates the data engineering pipeline that splits the iris
/// dataset and one-hot-encodes species labels. The single
/// <c>SplitAndEncodeStep</c> has arity 2×5 — its inputs are the raw
/// rows plus the configuration-bound <see cref="SplitAndEncodeStep.Options"/>
/// (sourced from the catalog as a configuration-bound item) and
/// it produces five outputs: features + train X/Y + test X/Y.
/// </summary>
public static class DataEngineeringFlow
{
  public static BuiltFlow Create(Catalog catalog, ILogger logger)
  {
    return FlowBuilder.CreateFlow(
      "DataEngineering",
      pipeline =>
      {
        pipeline.AddStep<
          IEnumerable<IrisRawSchema>,
          SplitAndEncodeStep.Options,
          IEnumerable<IrisFeatureSchema>,
          IEnumerable<FeatureVectorSchema>,
          IEnumerable<TargetLabelSchema>,
          IEnumerable<FeatureVectorSchema>,
          IEnumerable<TargetLabelSchema>
        >(
          label: "SplitAndEncode",
          transform: SplitAndEncodeStep.Create(logger),
          inputs: (catalog.IrisRaw, catalog.SplitOptions),
          outputs: (
            catalog.IrisFeatures,
            catalog.TrainX,
            catalog.TrainY,
            catalog.TestX,
            catalog.TestY
          )
        );
      }
    );
  }
}
