namespace Flowthru.Prelude;

/// <summary>
/// Declares a flow-scoped <see cref="IFlowResource"/> that the engine
/// acquires before pre-flight and releases (LIFO) after post-run. Any
/// DI-registered service can provide one; this is where a host declares
/// resource setup such as a Python runtime or an API session (catalogs hold
/// none). Storage a run writes is created by provisioning, not a resource.
/// </summary>
/// <remarks>
/// Register the implementing service in the DI container (typically as a
/// singleton alongside other extension infrastructure). The engine
/// discovers all <see cref="IFlowResourceProvider"/> registrations during
/// flow execution and includes their resources in the unified
/// acquire/release loop.
/// </remarks>
public interface IFlowResourceProvider
{
  /// <summary>
  /// The flow-scoped resource to bracket around execution, or <c>null</c>
  /// when no resource is needed for this run.
  /// </summary>
  IFlowResource? FlowResource { get; }
}
