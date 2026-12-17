using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using Flowthru.Step.Python.Internal;
using Microsoft.Build.Framework;

namespace Flowthru.Extensions.Python.Build;

/// <summary>
/// MSBuild task that writes the <c>flowthru_schemas</c> Python package from a consumer's
/// compiled <c>[FlowthruSchema]</c> types.
/// </summary>
/// <remarks>
/// The work happens in <c>PythonSchemaExporter</c>, called in the copy of this assembly that
/// sits in the consumer's output directory. Loading that copy, with the consumer and its
/// dependencies, into one collectible context means attribute and Arrow types match, and the
/// build process keeps no lock on the output files.
/// </remarks>
[ExcludeFromCodeCoverage] // Runs in the MSBuild process, which no test process profiles.
public class PythonSchemaExportTask : Microsoft.Build.Utilities.Task
{
  private const string ExtensionAssembly = "Flowthru.Extensions.Python";

  /// <summary>Path to the consumer's compiled assembly, beside its dependencies.</summary>
  [Required]
  public string AssemblyPath { get; set; } = string.Empty;

  /// <summary>Directory the <c>flowthru_schemas</c> package is written under.</summary>
  [Required]
  public string OutputDirectory { get; set; } = string.Empty;

  /// <inheritdoc/>
  public override bool Execute()
  {
    var context = new OutputDirectoryLoadContext(
      Path.GetDirectoryName(Path.GetFullPath(AssemblyPath))!
    );
    try
    {
      var consumer = context.LoadFile(Path.GetFullPath(AssemblyPath));
      var export = context
        .LoadFromAssemblyName(new AssemblyName(ExtensionAssembly))
        .GetType("Flowthru.Step.Python.Internal.PythonSchemaExporter", throwOnError: true)!
        .GetMethod("Export", BindingFlags.Public | BindingFlags.Static)!;

      var notices = (string[])export.Invoke(null, [consumer, OutputDirectory])!;
      foreach (var notice in notices)
        Log.LogMessage(MessageImportance.High, $"Python schemas: {notice}");
      return true;
    }
    catch (Exception ex)
    {
      Log.LogErrorFromException(
        ex is TargetInvocationException { InnerException: { } inner } ? inner : ex,
        showStackTrace: true
      );
      return false;
    }
    finally
    {
      context.Unload();
    }
  }
}
