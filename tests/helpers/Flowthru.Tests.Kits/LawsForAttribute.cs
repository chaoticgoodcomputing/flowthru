namespace Flowthru.Tests.Kits;

/// <summary>
/// Names the extension-surface type a laws kit covers. Put it on the kit's
/// abstract base class, once per type it covers; a generic type is named by
/// its definition (<c>typeof(IStorageAdapter&lt;&gt;)</c>).
/// </summary>
/// <remarks>
/// The kits are the list of extension surfaces: an architecture test reads
/// these attributes and fails when a public interface that declares members
/// has no kit naming it.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class LawsForAttribute(Type surface) : Attribute
{
  /// <summary>The interface (or abstract class) the kit's laws are written against.</summary>
  public Type Surface { get; } = surface;
}
