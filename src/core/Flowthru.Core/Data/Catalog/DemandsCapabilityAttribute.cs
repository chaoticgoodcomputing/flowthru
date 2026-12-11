namespace Flowthru.Data.Catalog;

/// <summary>
/// Marks a parameter that takes an item's view and needs one capability from
/// it, such as a bulk transfer's source, which needs <c>.BulkExportable()</c>.
/// Flowthru's analyzer reads it: passing the view of an item whose
/// declaration doesn't opt into <see cref="Capability"/> is a design-time
/// error (FT1414). The operation still demands the capability when the flow
/// is wired, for declarations the analyzer can't see.
/// </summary>
/// <remarks>
/// Extension Developers put it on engine-side operations that take
/// <see cref="InPlaceView{T}"/> parameters, naming the
/// <see cref="ItemCapability"/> each one uses.
/// </remarks>
/// <param name="capability">The capability's <see cref="ItemCapability"/> name.</param>
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class DemandsCapabilityAttribute(string capability) : Attribute
{
  /// <summary>The capability the parameter needs, as an <see cref="ItemCapability"/> name.</summary>
  public string Capability { get; } = capability;
}
