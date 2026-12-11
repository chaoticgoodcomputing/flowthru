using System.Runtime.CompilerServices;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Tests.Kits.Hosting;

/// <summary>
/// What the hosting kits share: a host built by the subclass, the small
/// catalog and flows the laws register, and their clean-up.
/// </summary>
public abstract class FlowthruHostKit
{
  private readonly List<IServiceProvider> _hosts = [];

  /// <summary>
  /// Build a host: register Flowthru in a fresh service collection, call
  /// <paramref name="configure"/> on the builder, and build the provider.
  /// Called once or more per law; each call is an independent host.
  /// </summary>
  protected abstract IServiceProvider CreateHost(Action<IFlowthruBuilder> configure);

  /// <summary>
  /// The service under test, from a host <see cref="CreateHost"/> built.
  /// A decorator's subclass wraps the host's service here.
  /// </summary>
  protected virtual IFlowthruService ServiceOf(IServiceProvider host) =>
    host.GetRequiredService<IFlowthruService>();

  /// <summary>
  /// A host whose cache manifest and recorded metadata are kept in memory, so
  /// a law leaves nothing on disk. The recorded metadata is in the test-only
  /// <see cref="PersistentMemoryMedium"/>, since a real host's must persist.
  /// </summary>
  protected IServiceProvider Host(Action<IFlowthruBuilder> configure)
  {
    var host = CreateHost(b =>
    {
      b.UseCacheStorage(c => c.Memory());
      b.UseRecordedMetadataStorage(m => m.Json().InPersistentMemory());
      configure(b);
    });
    _hosts.Add(host);
    return host;
  }

  /// <summary>The service of a fresh <see cref="Host"/>.</summary>
  protected IFlowthruService Service(Action<IFlowthruBuilder> configure) =>
    ServiceOf(Host(configure));

  /// <summary>A directory of the current law's own, removed after it.</summary>
  protected string Scratch =>
    _scratch ??= Directory
      .CreateDirectory(Path.Combine(Path.GetTempPath(), $"flowthru-kit-{Guid.NewGuid():N}"))
      .FullName;

  private string? _scratch;

  [TearDown]
  public async Task DisposeHosts()
  {
    if (_scratch is not null && Directory.Exists(_scratch))
      Directory.Delete(_scratch, recursive: true);
    _scratch = null;
    foreach (var host in _hosts)
    {
      if (host is IAsyncDisposable asyncDisposable)
        await asyncDisposable.DisposeAsync();
      else if (host is IDisposable disposable)
        disposable.Dispose();
    }
    _hosts.Clear();
  }

  /// <summary>
  /// A one-step flow, labelled <paramref name="label"/>, that reads
  /// <paramref name="input"/>, adds one, and writes <paramref name="output"/>,
  /// counting its runs in <paramref name="runs"/>.
  /// </summary>
  protected static BuiltFlow AddOne(
    string label,
    IItem<int> input,
    IItem<int> output,
    StrongBox<int>? runs = null
  ) =>
    FlowBuilder.CreateFlow(
      label,
      p =>
        p.AddStep<int, int>(
          $"{label}-add-one",
          x =>
          {
            if (runs is not null)
              Interlocked.Increment(ref runs.Value);
            return x + 1;
          },
          input,
          output
        )
    );

  /// <summary>An in-memory item already holding <paramref name="value"/>.</summary>
  protected static IItem<int> Stored(string label, int value)
  {
    var item = TestItems.Memory<int>(label);
    Ok(item.Save(value)).GetAwaiter().GetResult();
    return item;
  }

  /// <summary>An empty in-memory item.</summary>
  protected static IItem<int> Empty(string label) => TestItems.Memory<int>(label);

  /// <summary>The value <paramref name="item"/> holds; fails the law when it can't be loaded.</summary>
  protected static Task<int> ValueOf(IItem<int> item) => Ok(item.Load());

  /// <summary>A registration check that passes.</summary>
  protected static FlowIO<Validated<PreFlightError, FlowUnit>> Passes(IServiceProvider _) =>
    FlowIO.Pure(Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default));

  /// <summary>A registration check, attributed to <paramref name="hookId"/>, that fails.</summary>
  protected static Func<IServiceProvider, FlowIO<Validated<PreFlightError, FlowUnit>>> Fails(
    string hookId
  ) =>
    _ =>
      FlowIO.Pure(
        Validated<PreFlightError, FlowUnit>.Fail(
          new PreFlightError.RegistrationCheckFailed(hookId, "the kit's hook fails on purpose")
        )
      );

  /// <summary>Run <paramref name="io"/>; fail the law unless it succeeds.</summary>
  protected static async Task<T> Ok<T>(FlowIO<T> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<T>.Success>(),
      () => $"Expected success, got {result}."
    );
    return ((EffResult<T>.Success)result).Value;
  }

  /// <summary>
  /// A catalog the hosting laws register: one value, stored as JSON under
  /// <paramref name="directory"/>, carrying an <c>OnDemand</c> check,
  /// <see cref="NonNegative"/> (an in-memory value can't be checked on
  /// demand: nothing outlives the run).
  /// </summary>
  public sealed class KitCatalog(string directory) : CatalogAbstract
  {
    /// <summary>The label of the value's check.</summary>
    public const string NonNegative = "value should not be negative";

    /// <summary>The checked value.</summary>
    public IItem<Reading> Value =>
      Declare(
        Item.Of<Reading>("Value")
          .Check(
            condition: r => r.Value >= 0,
            label: NonNegative,
            at: Flowthru.Data.Quality.CheckAt.OnDemand
          )
          .Bind(b => b.Json().AtPath(Path.Combine(directory, "value.json")))
      );

    /// <summary>Where the flow over <see cref="Value"/> writes.</summary>
    public IItem<Reading> Next => Declare(Item.Of<Reading>("Next").Bind(b => b.Memory()));
  }

  /// <summary>The value <see cref="KitCatalog"/> stores.</summary>
  public sealed record Reading(int Value) : IStructuredSerializable;
}
