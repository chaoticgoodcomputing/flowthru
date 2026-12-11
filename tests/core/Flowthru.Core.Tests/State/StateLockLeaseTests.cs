using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// The state lock's lease is a host setting: every operation the host runs
/// (runs, check, migrate, clean) holds its locks for that long between
/// renewals, and renews a third of the way through.
/// </summary>
[TestFixture]
public class StateLockLeaseTests
{
  private static StateLocking Resolve(Action<ExecutionDefaults>? configure = null)
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      if (configure is not null)
        b.ConfigureExecution(configure);
    });
    return services.BuildServiceProvider().GetRequiredService<StateLocking>();
  }

  [Test]
  public void ByDefault_TheLeaseIsThirtySeconds_RenewedEveryTen()
  {
    var locking = Resolve();

    Assert.That(locking.Lease, Is.EqualTo(TimeSpan.FromSeconds(30)));
    Assert.That(locking.Renewal, Is.EqualTo(TimeSpan.FromSeconds(10)));
  }

  [Test]
  public void TheHostsExecutionDefaults_SetTheLease_AndTheRenewalFollowsIt()
  {
    var locking = Resolve(o => o.StateLockLease = TimeSpan.FromMinutes(2));

    Assert.That(locking.Lease, Is.EqualTo(TimeSpan.FromMinutes(2)));
    Assert.That(locking.Renewal, Is.EqualTo(TimeSpan.FromSeconds(40)));
  }

  [Test]
  public void ALeaseShorterThanThreeSeconds_IsRefusedWhenTheOptionsAreRead()
  {
    var ex = Assert.Throws<OptionsValidationException>(
      () => Resolve(o => o.StateLockLease = TimeSpan.FromSeconds(1))
    );

    Assert.That(ex!.Message, Does.Contain("StateLockLease"));
  }
}
