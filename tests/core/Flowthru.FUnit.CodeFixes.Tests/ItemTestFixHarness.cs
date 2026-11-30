using Flowthru.FUnit.SourceGenerators;
using Flowthru.Tests.Helpers;
using FUnit.SourceGenerators.Tests;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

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
    // The stubs are their own project named as Flowthru's assembly: the
    // analyzer tells framework code from the user's by assembly.
    var test = new CSharpCodeFixTest<ItemTestAnalyzer, TFix, NUnit4Verifier>();
    var stubs = new ProjectState("Flowthru.Core", LanguageNames.CSharp, "/stubs/", "cs");
    stubs.Sources.Add(("Stubs.cs", ItemTestStubs.Source));
    test.TestState.AdditionalProjects.Add("Flowthru.Core", stubs);
    test.TestState.AdditionalProjectReferences.Add("Flowthru.Core");
    test.TestState.Sources.Add(("Catalog.cs", source));
    test.FixedState.Sources.Add(("Catalog.cs", fixedSource));
    await test.RunAsync();
  }
}
