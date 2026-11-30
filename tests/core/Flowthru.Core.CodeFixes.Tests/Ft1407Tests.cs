using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the FT1407 code fix: a built-in check keeps only the timings it
/// can run at, and a write target on a read-only item is removed.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1407Tests
{
  private const string Stubs = """
    namespace Flowthru.Data.Quality
    {
        [System.Flags]
        public enum CheckAt
        {
            Auto = 0, PreFlightSample = 1, PreFlightFull = 2, BeforeWrite = 4,
            AfterWrite = 8, BeforeRead = 16, OnDemand = 32, Promise = BeforeWrite | AfterWrite,
        }
    }

    namespace System.Runtime.CompilerServices
    {
        internal static class IsExternalInit { }
    }

    namespace Flowthru.Data.Storage
    {
        public record StorageTraits { public bool CanWrite { get; init; } = true; }
    }

    namespace Flowthru.Data.Catalog
    {
        using System;
        using Flowthru.Data.Quality;
        using Flowthru.Data.Storage;

        public sealed class SingleEnvironment { }

        public sealed class ItemAnchor<T, TEnv>
        {
            public ItemAnchor<T, TEnv> Constrain(Func<StorageTraits, StorageTraits> constrain) => this;
            public ItemAnchor<T, TEnv> CheckExists(CheckAt at = CheckAt.Auto) => this;
            public ItemAnchor<T, TEnv> CheckEveryRowDeserializes(CheckAt at = CheckAt.Auto) => this;
            public ItemAnchor<T, TEnv> CheckWriteTarget(CheckAt at = CheckAt.Auto) => this;
            public ItemAnchor<T, TEnv> CheckGroup(
                CheckAt at, Func<ItemAnchor<T, SingleEnvironment>, ItemAnchor<T, SingleEnvironment>> group) => this;
        }

        public static class Item
        {
            public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
        }
    }
    """;

  private static string Consumer(string declaration) =>
    Stubs
    + $$"""

      namespace TestProject
      {
          using Flowthru.Data.Catalog;
          using Flowthru.Data.Quality;

          public class Catalog
          {
              public object Companies =>
                  {{declaration}};
          }
      }
      """;

  private static Task Verify(string source, string fixedSource) =>
    new CSharpCodeFixTest<CheckTimingAnalyzer, Ft1407FixBuiltinTimingFix, NUnit4Verifier>
    {
      TestCode = source,
      FixedCode = fixedSource,
    }.RunAsync();

  [Test]
  public async Task AStepTiming_IsDropped_KeepingTheRest()
  {
    await Verify(
      Consumer(
        """Item.Of<int>("Companies").CheckExists({|FT1407:at: CheckAt.BeforeRead | CheckAt.OnDemand|})"""
      ),
      Consumer("""Item.Of<int>("Companies").CheckExists(at: CheckAt.OnDemand)""")
    );
  }

  [Test]
  public async Task DeserializesOnTheSample_KeepsTheFullTier()
  {
    await Verify(
      Consumer(
        """Item.Of<int>("Companies").CheckEveryRowDeserializes({|FT1407:at: CheckAt.PreFlightSample | CheckAt.PreFlightFull|})"""
      ),
      Consumer("""Item.Of<int>("Companies").CheckEveryRowDeserializes(at: CheckAt.PreFlightFull)""")
    );
  }

  [Test]
  public async Task NothingLeft_RemovesAt()
  {
    await Verify(
      Consumer("""Item.Of<int>("Companies").CheckExists({|FT1407:at: CheckAt.Promise|})"""),
      Consumer("""Item.Of<int>("Companies").CheckExists()""")
    );
  }

  [Test]
  public async Task AWriteTargetOnAReadOnlyItem_IsRemoved()
  {
    await Verify(
      Consumer(
        """{|FT1407:Item.Of<int>("Companies").Constrain(t => t with { CanWrite = false }).CheckWriteTarget()|}"""
      ),
      Consumer("""Item.Of<int>("Companies").Constrain(t => t with { CanWrite = false })""")
    );
  }

  [Test]
  public async Task AWriteTargetInAGroupOnAReadOnlyItem_IsRemoved()
  {
    await Verify(
      Consumer(
        """Item.Of<int>("Companies").Constrain(t => t with { CanWrite = false }).CheckGroup(at: CheckAt.PreFlightFull, group: g => {|FT1407:g.CheckExists().CheckWriteTarget()|})"""
      ),
      Consumer(
        """Item.Of<int>("Companies").Constrain(t => t with { CanWrite = false }).CheckGroup(at: CheckAt.PreFlightFull, group: g => g.CheckExists())"""
      )
    );
  }
}
