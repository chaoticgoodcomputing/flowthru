using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace FUnit.SourceGenerators.Tests;

/// <summary>
/// Stand-ins for test-framework references. The generators only read
/// <c>compilation.ReferencedAssemblyNames</c>, so an empty assembly named
/// <c>nunit.framework</c> is enough to flip framework detection to NUnit.
/// </summary>
internal static class TestFrameworkStubs
{
  /// <summary>An empty assembly named <c>nunit.framework</c>.</summary>
  public static MetadataReference NUnit { get; } = Named("nunit.framework");

  private static MetadataReference Named(string assemblyName)
  {
    var compilation = CSharpCompilation.Create(
      assemblyName,
      syntaxTrees: new[] { CSharpSyntaxTree.ParseText("") },
      references: new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
      options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
    );

    using var stream = new MemoryStream();
    var emit = compilation.Emit(stream);
    if (!emit.Success)
    {
      throw new InvalidOperationException(
        "Failed to emit stub assembly: "
          + string.Join("; ", emit.Diagnostics.Select(d => d.GetMessage()))
      );
    }
    stream.Position = 0;
    return MetadataReference.CreateFromStream(stream);
  }
}
