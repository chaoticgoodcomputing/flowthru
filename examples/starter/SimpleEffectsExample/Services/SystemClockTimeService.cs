namespace SimpleEffectsExample.Services;

/// <summary>
/// Offline <see cref="IRemoteTimeService"/> that reads the local system clock.
/// Selected with <c>RemoteTime:Source = SystemClock</c> (in
/// <c>appsettings.json</c>, or the <c>RemoteTime__Source</c> environment
/// variable) so the Flow can run where <c>timeapi.io</c> is unreachable, such
/// as an offline machine or a test run.
/// </summary>
public sealed class SystemClockTimeService : IRemoteTimeService
{
  /// <inheritdoc/>
  public Task<DateTimeOffset> GetCurrentUtcAsync(CancellationToken cancellationToken = default) =>
    Task.FromResult(DateTimeOffset.UtcNow);
}
