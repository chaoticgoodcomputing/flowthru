using Flowthru.FUnit.SourceGenerators;
using Flowthru.Tests.Helpers;
using FUnit.SourceGenerators.Tests;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.FUnit.CodeFixes.Tests;

/// <summary>
/// Runs an item-test code fix (ADR 0015) on a consumer source compiled next to
/// the shared Core and FUnit stubs.
/// </summary>
internal static class ItemTestFixHarness
{
  public static async Task VerifyAsync<TFix>(string source, string fixedSource)
    where TFix : CodeFixProvider, new()
  {
    var test = new CSharpCodeFixTest<ItemTestAnalyzer, TFix, NUnit4Verifier>();
    test.TestState.Sources.Add(("Stubs.cs", ItemTestStubs.Source));
    test.TestState.Sources.Add(("Catalog.cs", source));
    test.FixedState.Sources.Add(("Stubs.cs", ItemTestStubs.Source));
    test.FixedState.Sources.Add(("Catalog.cs", fixedSource));
    await test.RunAsync();
  }
}
