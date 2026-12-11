using System.Reflection;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// The query compiler behind <see cref="FilteredQuery"/>'s probe: it has no
/// database, so running the probe's query fails instead of reaching one.
/// </summary>
internal class UnreachableQueryCompiler : DispatchProxy
{
  /// <inheritdoc/>
  protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
    throw new InvalidOperationException(
      "A WithQuery(…) customizer ran its query while Flowthru inspected it."
    );
}
