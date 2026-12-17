using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;

namespace Flowthru.Step.Python.Internal;

/// <summary>
/// Loads a built project and its dependencies from its output directory, from memory, so the
/// build keeps no lock on the files. Used by <c>PythonSchemaExportTask</c>.
/// </summary>
/// <remarks>
/// A file of its own rather than nested in the task: reflecting over a type nested in an
/// MSBuild task loads MSBuild, which isn't there outside a build.
/// </remarks>
[ExcludeFromCodeCoverage] // Runs in the MSBuild process, which no test process profiles.
internal sealed class OutputDirectoryLoadContext(string directory)
  : AssemblyLoadContext("flowthru-schema-export", isCollectible: true)
{
  public Assembly LoadFile(string path)
  {
    using var stream = new MemoryStream(File.ReadAllBytes(path));
    return LoadFromStream(stream);
  }

  protected override Assembly? Load(AssemblyName name)
  {
    var path = Path.Combine(directory, $"{name.Name}.dll");
    return File.Exists(path) ? LoadFile(path) : null;
  }
}
