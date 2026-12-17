using Flowthru.Flow;
using Minimal.Catalogs;
using Minimal.Catalogs.Schemas;
using Minimal.Flows.Greetings.Steps;

namespace Minimal.Flows.Greetings;

/// <summary>
/// A simple greeting transformation pipeline demonstrating Flowthru's core concepts.
/// </summary>
public static class GreetingsFlow
{
  #region docs:flow-wiring
  public static BuiltFlow Create(Catalog catalog)
  {
    return FlowBuilder.CreateFlow(
      "Greetings",
      pipeline =>
      {
        pipeline.AddStep<IEnumerable<NameSchema>, IEnumerable<GreetingSchema>>(
          label: "CreateHello",
          transform: CreateHelloStep.Create(),
          inputs: catalog.Names,
          outputs: catalog.HelloGreetings
        );

        pipeline.AddStep<
          IEnumerable<GreetingSchema>,
          IEnumerable<GoodbyeSchema>,
          IEnumerable<SoLongSchema>
        >(
          label: "TransformGreetings",
          transform: TransformGreetingsStep.Create(),
          inputs: catalog.HelloGreetings,
          outputs: (catalog.Goodbyes, catalog.SoLongs)
        );
      }
    );
  }
  #endregion
}
