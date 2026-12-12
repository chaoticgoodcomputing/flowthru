using Flowthru.Data.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// The parsing and service-resolution helpers every binding description
/// shares: a malformed configured value names its key, and a missing service
/// says how to register it.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class BindingHelpersTests
{
  [TestCase("true", true)]
  [TestCase(" False ", false)]
  public void ParseBool_ReadsTrueAndFalse(string text, bool expected)
  {
    Assert.That(BindingValues.ParseBool("AllowEmpty", text), Is.EqualTo(expected));
  }

  [Test]
  public void ParseBool_Malformed_NamesTheKeyAndTheValue()
  {
    Assert.That(
      () => BindingValues.ParseBool("AllowEmpty", "maybe"),
      Throws
        .InstanceOf<InvalidOperationException>()
        .With.Message.Contain("AllowEmpty")
        .And.Message.Contain("maybe")
    );
  }

  [TestCase("1", 1)]
  [TestCase("500", 500)]
  public void ParsePositiveInt_ReadsPositiveIntegers(string text, int expected)
  {
    Assert.That(BindingValues.ParsePositiveInt("PageSize", text), Is.EqualTo(expected));
  }

  [TestCase("0")]
  [TestCase("-3")]
  [TestCase("many")]
  public void ParsePositiveInt_Malformed_NamesTheKey(string text)
  {
    Assert.That(
      () => BindingValues.ParsePositiveInt("PageSize", text),
      Throws.InstanceOf<InvalidOperationException>().With.Message.Contain("PageSize")
    );
  }

  [Test]
  public void RequireService_Registered_ReturnsIt()
  {
    var clock = new Clock();
    using var services = new ServiceCollection().AddSingleton(clock).BuildServiceProvider();

    var context = new BindingContext(services: services).ForItem("Rows");

    Assert.That(context.RequireService<Clock>("Register it."), Is.SameAs(clock));
  }

  [Test]
  public void RequireService_Unregistered_NamesTheItemTheServiceAndHowToRegister()
  {
    using var services = new ServiceCollection().BuildServiceProvider();

    var context = new BindingContext(services: services).ForItem("Rows");

    Assert.That(
      () => context.RequireService<Clock>("Register it with services.AddClock()."),
      Throws
        .InstanceOf<InvalidOperationException>()
        .With.Message.Contain("Rows")
        .And.Message.Contain(nameof(Clock))
        .And.Message.Contain("services.AddClock()")
    );
  }

  [Test]
  public void RequireService_WithoutHostServices_SaysToRegisterTheCatalog()
  {
    Assert.That(
      () => BindingContext.Empty.ForItem("Rows").RequireService<Clock>("Register it."),
      Throws
        .InstanceOf<InvalidOperationException>()
        .With.Message.Contain(nameof(Clock))
        .And.Message.Contain("RegisterCatalog")
    );
  }

  [Test]
  public void RequireService_GenericService_IsNamedAsWritten()
  {
    using var services = new ServiceCollection().BuildServiceProvider();

    Assert.That(
      () => new BindingContext(services: services).RequireService<IComparer<Clock>>("Register it."),
      Throws.InstanceOf<InvalidOperationException>().With.Message.Contain("IComparer<Clock>")
    );
  }

  private sealed class Clock;
}
