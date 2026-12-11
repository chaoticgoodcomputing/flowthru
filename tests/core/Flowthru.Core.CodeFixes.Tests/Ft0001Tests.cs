using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Algebra;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the FT0001 code fix: add an arm for every case a switch over a
/// closed sum leaves unhandled.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft0001Tests
{
  private const string Sums = """
    namespace System.Runtime.CompilerServices
    {
        internal static class IsExternalInit { }
    }

    namespace Sample
    {
        public abstract record Deployment
        {
            private Deployment() { }
            public sealed record Development : Deployment;
            public sealed record Staging : Deployment;
            public sealed record Production : Deployment;
        }

        public abstract record Result<T>
        {
            private Result() { }
            public sealed record Success(T Value) : Result<T>;
            public sealed record Failure(string Reason) : Result<T>;
        }
    }
    """;

  private static string Consumer(string member) =>
    Sums
    + $$"""

      namespace Sample
      {
          using System;
          using static Sample.Deployment;

          public static class Consumer
          {
      {{member}}
          }
      }
      """;

  private static Task Verify(string source, string fixedSource) =>
    new CSharpCodeFixTest<ClosedSumExhaustivenessAnalyzer, Ft0001AddMissingArmsFix, NUnit4Verifier>
    {
      TestCode = source,
      FixedCode = fixedSource,
      NumberOfIncrementalIterations = 1,
      NumberOfFixAllIterations = 1,
    }.RunAsync();

  [Test]
  public async Task AMissingCase_GetsAnArmNamedThroughUsingStatic()
  {
    await Verify(
      Consumer(
        """
                public static string Pick(Deployment env) => env {|FT0001:switch|}
                {
                    Development => "parquet",
                    Production => "postgres",
                };
        """
      ),
      Consumer(
        """
                public static string Pick(Deployment env) => env switch
                {
                    Development => "parquet",
                    Production => "postgres",
                    Staging => throw new NotImplementedException(),
                };
        """
      )
    );
  }

  [Test]
  public async Task ALastArmWithoutATrailingComma_GetsOne()
  {
    await Verify(
      Consumer(
        """
                public static string Pick(Deployment env) => env {|FT0001:switch|}
                {
                    Development => "parquet",
                    Production => "postgres"
                };
        """
      ),
      Consumer(
        """
                public static string Pick(Deployment env) => env switch
                {
                    Development => "parquet",
                    Production => "postgres",
                    Staging => throw new NotImplementedException(),
                };
        """
      )
    );
  }

  [Test]
  public async Task EveryMissingCase_IsAddedInOneFix()
  {
    await Verify(
      Consumer(
        """
                public static string Pick(Deployment env) => env {|FT0001:{|FT0001:switch|}|}
                {
                    Development => "parquet",
                };
        """
      ),
      Consumer(
        """
                public static string Pick(Deployment env) => env switch
                {
                    Development => "parquet",
                    Staging => throw new NotImplementedException(),
                    Production => throw new NotImplementedException(),
                };
        """
      )
    );
  }

  [Test]
  public async Task MissingCasesBehindADiscardArm_AreAddedBeforeIt()
  {
    await Verify(
      Consumer(
        """
                public static string Pick(Deployment env) => env {|FT0001:{|FT0001:switch|}|}
                {
                    Development => "parquet",
                    _ => "postgres",
                };
        """
      ),
      Consumer(
        """
                public static string Pick(Deployment env) => env switch
                {
                    Development => "parquet",
                    Staging => throw new NotImplementedException(),
                    Production => throw new NotImplementedException(),
                    _ => "postgres",
                };
        """
      )
    );
  }

  [Test]
  public async Task AGenericSum_NamesTheConstructedCase()
  {
    await Verify(
      Consumer(
        """
                public static int Value(Result<int> result) => result {|FT0001:switch|}
                {
                    Result<int>.Success ok => ok.Value,
                };
        """
      ),
      Consumer(
        """
                public static int Value(Result<int> result) => result switch
                {
                    Result<int>.Success ok => ok.Value,
                    Result<int>.Failure => throw new NotImplementedException(),
                };
        """
      )
    );
  }

  private const string TwoSwitches = """
            public static string Pick(Deployment env) => env {|FT0001:switch|}
            {
                Development => "parquet",
                Production => "postgres",
            };

            public static int Rank(Deployment env) => env {|FT0001:switch|}
            {
                Development => 0,
                Staging => 1,
            };
    """;

  private const string TwoSwitchesFixed = """
            public static string Pick(Deployment env) => env switch
            {
                Development => "parquet",
                Production => "postgres",
                Staging => throw new NotImplementedException(),
            };

            public static int Rank(Deployment env) => env switch
            {
                Development => 0,
                Staging => 1,
                Production => throw new NotImplementedException(),
            };
    """;

  [Test]
  public async Task FixAll_FixesTwoSwitchesInOneDocument() =>
    await new CSharpCodeFixTest<
      ClosedSumExhaustivenessAnalyzer,
      Ft0001AddMissingArmsFix,
      NUnit4Verifier
    >
    {
      TestCode = Consumer(TwoSwitches),
      FixedCode = Consumer(TwoSwitchesFixed),
      NumberOfIncrementalIterations = 2,
      NumberOfFixAllIterations = 1,
    }.RunAsync();

  [Test]
  public async Task FixAll_FixesSwitchesAcrossDocuments()
  {
    static string Second(string member) =>
      $$"""
        namespace Sample
        {
            using System;
            using static Sample.Deployment;

            public static class Other
            {
        {{member}}
            }
        }
        """;

    var test = new CSharpCodeFixTest<
      ClosedSumExhaustivenessAnalyzer,
      Ft0001AddMissingArmsFix,
      NUnit4Verifier
    >
    {
      NumberOfIncrementalIterations = 4,
      NumberOfFixAllIterations = 1,
      // Fix All in Document fixes one document per pass.
      NumberOfFixAllInDocumentIterations = 2,
    };
    test.TestState.Sources.Add(("/0/A.cs", Consumer(TwoSwitches)));
    test.TestState.Sources.Add(("/0/B.cs", Second(TwoSwitches)));
    test.FixedState.Sources.Add(("/0/A.cs", Consumer(TwoSwitchesFixed)));
    test.FixedState.Sources.Add(("/0/B.cs", Second(TwoSwitchesFixed)));
    await test.RunAsync();
  }
}
