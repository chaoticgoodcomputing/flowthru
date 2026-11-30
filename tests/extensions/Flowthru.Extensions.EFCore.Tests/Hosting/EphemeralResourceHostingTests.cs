using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests.Hosting;

/// <summary>
/// <c>UseEphemeralDatabase&lt;TContext&gt;</c> and
/// <c>UseEphemeralSchema&lt;TContext&gt;</c>: the host provisions an ephemeral
/// database or schema around each run, with the context factory resolved
/// from DI, so no catalog holds a connection (ADR 0011).
/// </summary>
[TestFixture]
[Category("EFCore")]
[Category("Lifecycle")]
public class EphemeralResourceHostingTests
{
  private string _dbPath = null!;

  [SetUp]
  public void SetUp()
  {
    _dbPath = Path.Combine(Path.GetTempPath(), $"flowthru-efcore-host-{Guid.NewGuid():N}.db");
  }

  [TearDown]
  public void TearDown()
  {
    if (File.Exists(_dbPath))
    {
      try
      {
        File.Delete(_dbPath);
      }
      catch
      { /* best effort */
      }
    }
  }

  [Test]
  public async Task UseEphemeralDatabase_ProvisionsTheDatabaseForTheRun_AndDropsItAfter()
  {
    var existedDuringRun = false;
    var services = new ServiceCollection();
    services.AddDbContextFactory<TestDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
    services.AddFlowthru(b =>
    {
      b.UseEphemeralDatabase<TestDbContext>(_dbPath);
      b.RegisterFlow(
        "probe",
        () =>
          FlowBuilder.CreateFlow(
            "probe",
            p => p.AddStep("check", () => existedDuringRun = File.Exists(_dbPath))
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(existedDuringRun, Is.True, "Acquire creates the database before the run.");
    Assert.That(File.Exists(_dbPath), Is.False, "Release drops it after a successful run.");
  }

  [Test]
  public async Task UseEphemeralSchema_WithoutAFactory_FailsTheRunSayingHowToRegisterIt()
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseEphemeralSchema<TestDbContext>("staging");
      b.RegisterFlow("noop", () => FlowBuilder.CreateFlow("noop", p => p.AddStep("s", () => { })));
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync();

    var failure = result.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(failure.StepLabel, Is.EqualTo("resource.acquire"));
    Assert.That(failure.Error.ToString(), Does.Contain("AddDbContextFactory"));
  }

  [Test]
  public async Task ConcurrentFirstUse_BuildsTheResourceOnce()
  {
    // Every build resolves the factory; a slow resolution widens the window
    // two first callers would both build in.
    var builds = 0;
    var services = new ServiceCollection();
    services.AddTransient<IDbContextFactory<TestDbContext>>(_ =>
    {
      Interlocked.Increment(ref builds);
      Thread.Sleep(50);
      return new TestSqliteFactory(
        new DbContextOptionsBuilder<TestDbContext>().UseSqlite($"Data Source={_dbPath}").Options
      );
    });
    services.AddFlowthru(b => b.UseEphemeralDatabase<TestDbContext>(_dbPath));
    await using var sp = services.BuildServiceProvider();
    var provider = sp.GetServices<IFlowResourceProvider>().Single();
    using var start = new Barrier(8);

    var resources = await Task.WhenAll(
      Enumerable
        .Range(0, 8)
        .Select(_ =>
          Task.Run(() =>
          {
            start.SignalAndWait();
            return provider.FlowResource;
          })
        )
    );

    Assert.That(builds, Is.EqualTo(1));
    Assert.That(resources.Distinct().Count(), Is.EqualTo(1));
  }

  [Test]
  public void AFailedFactoryResolution_IsNotCached_SoTheNextUseRetries()
  {
    // The first resolution throws (a transient fault in the factory's own
    // construction); a cached exception would fail every later run too.
    var attempts = 0;
    var services = new ServiceCollection();
    services.AddTransient<IDbContextFactory<TestDbContext>>(_ =>
    {
      if (Interlocked.Increment(ref attempts) == 1)
        throw new InvalidOperationException("transient factory fault");
      return new TestSqliteFactory(
        new DbContextOptionsBuilder<TestDbContext>().UseSqlite($"Data Source={_dbPath}").Options
      );
    });
    services.AddFlowthru(b => b.UseEphemeralDatabase<TestDbContext>(_dbPath));
    using var sp = services.BuildServiceProvider();
    var provider = sp.GetServices<IFlowResourceProvider>().Single();

    Assert.That(() => provider.FlowResource, Throws.InvalidOperationException);
    Assert.That(provider.FlowResource, Is.Not.Null);
    Assert.That(provider.FlowResource, Is.SameAs(provider.FlowResource), "a success is cached");
    Assert.That(attempts, Is.EqualTo(2));
  }

  [Test]
  public void UseEphemeralSchema_RejectsAnEmptySchemaName()
  {
    var services = new ServiceCollection();

    Assert.That(
      () => services.AddFlowthru(b => b.UseEphemeralSchema<TestDbContext>(" ")),
      Throws.ArgumentException
    );
  }
}
