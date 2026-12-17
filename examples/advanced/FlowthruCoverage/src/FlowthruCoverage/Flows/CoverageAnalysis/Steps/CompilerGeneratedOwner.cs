using System.Text.RegularExpressions;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Coverage.Steps;

/// <summary>
/// Names the user-written method a compiler-generated Cobertura class/method
/// belongs to. The C# compiler moves the bodies of async and iterator methods
/// into state machines, and lambdas, closures and local functions into
/// synthesized members; the report lists their lines under those names. The
/// lines are the user's source lines, so they belong to the method they were
/// written in.
/// </summary>
/// <remarks>
/// <para>
/// Generated names always start with <c>&lt;</c>: C# spells generic arity with a
/// backtick (<c>Foo`1</c>), and an explicit interface implementation keeps its
/// type arguments inside the name (<c>Ns.IAnd&lt;TSelf,TSelf&gt;.get_Left</c>), so
/// only a leading <c>&lt;</c> marks a generated segment. The shapes, with the
/// method they fold to:
/// </para>
/// <list type="table">
///   <item><term><c>Outer/&lt;M&gt;d__4</c> · <c>MoveNext</c></term><description>async or iterator <c>M</c></description></item>
///   <item><term><c>Outer/&lt;&gt;c</c> · <c>&lt;M&gt;b__4_0</c></term><description>a static lambda in <c>M</c></description></item>
///   <item><term><c>Outer</c> · <c>&lt;M&gt;b__4_0</c></term><description>a lambda in <c>M</c> that captures <c>this</c></description></item>
///   <item><term><c>Outer/&lt;&gt;c__DisplayClass4_0</c> · <c>&lt;M&gt;b__0</c></term><description>a closure in <c>M</c></description></item>
///   <item><term><c>Outer</c> · <c>&lt;M&gt;g__Local|4_0</c></term><description>a local function in <c>M</c></description></item>
///   <item><term><c>Outer/&lt;&gt;c__DisplayClass4_0/&lt;&lt;M&gt;g__F|0&gt;d</c> · <c>MoveNext</c></term><description>an async local function in <c>M</c></description></item>
/// </list>
/// </remarks>
public static partial class CompilerGeneratedOwner
{
  /// <summary>Where a Cobertura class/method's lines belong.</summary>
  /// <param name="Class">The user-written class.</param>
  /// <param name="Method">The user-written method; the reported method itself when the name doesn't say.</param>
  /// <param name="Ordinal">The compiler's ordinal of the owner among its class's members, or <c>-1</c>.</param>
  /// <param name="IsGenerated">Whether the class or method is compiler-generated.</param>
  public readonly record struct Owner(string Class, string Method, int Ordinal, bool IsGenerated);

  /// <summary>The owner of Cobertura class <paramref name="className"/>'s method <paramref name="methodName"/>.</summary>
  public static Owner Of(string className, string methodName)
  {
    var segments = className.Split('/');
    var firstGenerated = Array.FindIndex(segments, 1, s => s.StartsWith('<'));
    var methodGenerated = methodName.StartsWith('<');
    if (firstGenerated < 0 && !methodGenerated)
      return new Owner(className, methodName, -1, false);

    var ownerClass = firstGenerated < 0 ? className : string.Join('/', segments[..firstGenerated]);
    var names = (firstGenerated < 0 ? [] : segments[firstGenerated..]).Append(methodName).ToList();
    var owner = names
      .Select(n => OwnerName().Match(n))
      .FirstOrDefault(m => m.Success)
      ?.Groups[1]
      .Value;
    var ordinal = names
      .Select(n => OrdinalPattern().Match(n))
      .Where(m => m.Success)
      .Select(m => int.Parse(m.Groups.Values.Skip(1).First(g => g.Success).Value))
      .DefaultIfEmpty(-1)
      .First();
    return new Owner(ownerClass, owner ?? methodName, ordinal, true);
  }

  [GeneratedRegex(@"^<+([^<>|]+)>")]
  private static partial Regex OwnerName();

  [GeneratedRegex(@"d__(\d+)|b__(\d+)_|DisplayClass(\d+)_|\|(\d+)_|<>c__(\d+)")]
  private static partial Regex OrdinalPattern();

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="CompilerGeneratedOwner"/>.</summary>
  public class Tests : FUnitContext
  {
    [Test]
    public void AsyncStateMachine_FoldsIntoItsMethod() =>
      Assert.That(
        Of("Flowthru.Core.Cli.FlowthruCli/<CleanAsync>d__7", "MoveNext"),
        Is.EqualTo(new Owner("Flowthru.Core.Cli.FlowthruCli", "CleanAsync", 7, true))
      );

    [Test]
    public void StaticLambda_FoldsIntoItsMethod() =>
      Assert.That(
        Of("Flowthru.Core.Flows.Flow/<>c", "<ExecuteStepAsync>b__50_0"),
        Is.EqualTo(new Owner("Flowthru.Core.Flows.Flow", "ExecuteStepAsync", 50, true))
      );

    [Test]
    public void GenericMethodLambdaCache_FoldsIntoItsMethod() =>
      Assert.That(
        Of("Flowthru.FUnit.Samples.SampleBuilder/<>c__2`1", "<FromCsv>b__2_0"),
        Is.EqualTo(new Owner("Flowthru.FUnit.Samples.SampleBuilder", "FromCsv", 2, true))
      );

    [Test]
    public void InstanceLambda_FoldsIntoItsMethod() =>
      Assert.That(
        Of("Flowthru.Core.Flows.Flow", "<Run>b__12_3"),
        Is.EqualTo(new Owner("Flowthru.Core.Flows.Flow", "Run", 12, true))
      );

    [Test]
    public void Closure_FoldsIntoItsMethod() =>
      Assert.That(
        Of("Flowthru.Core.Flows.Flow/<>c__DisplayClass50_0", "<ExecuteStepAsync>b__1"),
        Is.EqualTo(new Owner("Flowthru.Core.Flows.Flow", "ExecuteStepAsync", 50, true))
      );

    [Test]
    public void LocalFunction_FoldsIntoItsMethod() =>
      Assert.That(
        Of("Ns.Outer", "<Plan>g__Visit|6_0"),
        Is.EqualTo(new Owner("Ns.Outer", "Plan", 6, true))
      );

    [Test]
    public void AsyncLocalFunctionInClosure_FoldsIntoTheEnclosingMethod() =>
      Assert.That(
        Of("Ns.Outer/<>c__DisplayClass6_0/<<Plan>g__Fetch|0>d", "MoveNext"),
        Is.EqualTo(new Owner("Ns.Outer", "Plan", 6, true))
      );

    [Test]
    public void NestedTypeStateMachine_KeepsTheNestedOwner() =>
      Assert.That(
        Of("Ns.Outer/Inner/<Load>d__21", "MoveNext"),
        Is.EqualTo(new Owner("Ns.Outer/Inner", "Load", 21, true))
      );

    [Test]
    public void ConstructorLambda_FoldsIntoTheConstructor() =>
      Assert.That(Of("Ns.Outer/<>c", "<.ctor>b__3_0").Method, Is.EqualTo(".ctor"));

    [Test]
    public void ExplicitInterfaceImplementation_IsUserWritten() =>
      Assert.That(
        Of("Flowthru.Prelude.Both`2", "Flowthru.Prelude.IAnd<TSelf,TSelf>.get_Left").IsGenerated,
        Is.False
      );

    [Test]
    public void HandWrittenMoveNext_IsUserWritten() =>
      Assert.That(Of("MyApp.CustomEnumerator", "MoveNext").IsGenerated, Is.False);

    [Test]
    public void GenericClass_IsUserWritten() =>
      Assert.That(Of("MyApp.Container`1", "Add").IsGenerated, Is.False);
  }
#endif
}
