using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Storage;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for FT1418 and its code fix: an assignment to a removed
/// <c>StorageTraits</c> member is reported and deleted, and an initializer
/// left empty goes with it.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1418Tests
{
  private const string Stubs = """
    namespace Flowthru.Data.Storage
    {
        public record StorageTraits
        {
            public bool CanRead { get; set; } = true;
            public bool CanWrite { get; set; } = true;
        }
    }

    namespace Elsewhere
    {
        public sealed class Traits
        {
            public bool CanStream { get; set; }
        }
    }
    """;

  private static string Adapter(string body) =>
    $$"""
      namespace TestProject
      {
          using Flowthru.Data.Storage;

          public sealed class Adapter
          {
      {{body}}
          }
      }
      """;

  private static CSharpCodeFixTest<
    StorageTraitRemovedAnalyzer,
    Ft1418RemoveStorageTraitFix,
    NUnit4Verifier
  > Test(string before, string after)
  {
    var test =
      new CSharpCodeFixTest<
        StorageTraitRemovedAnalyzer,
        Ft1418RemoveStorageTraitFix,
        NUnit4Verifier
      >();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(("/0/Adapter.cs", Adapter(before)));
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/Adapter.cs", Adapter(after)));
    return test;
  }

  private static string Removed(string member, string value) =>
    $"{{|FT1418:{{|CS0117:{member}|}} = {value}|}}";

  [Test]
  public async Task TheOnlyAssignment_TakesTheInitializerWithIt() =>
    await Test(
        $"        public StorageTraits Traits => new() {{ {Removed("CanStream", "true")} }};",
        "        public StorageTraits Traits => new();"
      )
      .RunAsync();

  [Test]
  public async Task AKeptMember_StaysInTheInitializer() =>
    await Test(
        $"        public StorageTraits Traits => new StorageTraits {{ CanWrite = false, {Removed("IsPersistent", "false")}, {Removed("IsTransactional", "true")} }};",
        "        public StorageTraits Traits => new StorageTraits { CanWrite = false };"
      )
      .RunAsync();

  [Test]
  public async Task AMultiLineInitializer_KeepsItsLayout_AndItsTrailingComma() =>
    await Test(
        $$"""
                public StorageTraits Traits =>
                    new()
                    {
                        CanRead = true,
                        {{Removed("IsPersistent", "true")}},
                        CanWrite = true,
                        {{Removed("CanStream", "true")}},
                    };
        """,
        """
                public StorageTraits Traits =>
                    new()
                    {
                        CanRead = true,
                        CanWrite = true,
                    };
        """
      )
      .RunAsync();

  [Test]
  public async Task AWithExpressionLeftEmpty_BecomesItsReceiver() =>
    await Test(
        $"        public StorageTraits Narrow(StorageTraits traits) => traits with {{ {Removed("CanAppend", "true")} }};",
        "        public StorageTraits Narrow(StorageTraits traits) => traits;"
      )
      .RunAsync();

  [Test]
  public async Task AnotherTypesMember_IsNotReported()
  {
    var test = new CSharpAnalyzerTest<StorageTraitRemovedAnalyzer, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      (
        "/0/Adapter.cs",
        Adapter("        public object Traits => new Elsewhere.Traits { CanStream = true };")
      )
    );
    await test.RunAsync();
  }
}
