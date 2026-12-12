using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the FT1405 code fix (name a positional check label) and the
/// FT1406 code fix (make an item label a configuration key).
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1405Ft1406Tests
{
  private const string Stubs = """
    namespace Flowthru.Data.Catalog
    {
        using System;
        using System.Collections.Generic;

        public sealed class SingleEnvironment { }

        public sealed class ItemAnchor<T, TEnv>
        {
            public ItemAnchor<T, TEnv> Check(Func<T, bool> condition, string label, int at = 0) => this;
        }

        public static class Item
        {
            public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
        }
    }
    """;

  private static string Consumer(string declaration) =>
    Stubs
    + $$"""

      namespace TestProject
      {
          using Flowthru.Data.Catalog;

          public class Catalog
          {
              private const string Prefix = "Raw:";

              public object Count =>
                  {{declaration}};
          }
      }
      """;

  private static Task VerifyFt1405(string source, string fixedSource) =>
    new CSharpCodeFixTest<CheckLabelNamedAnalyzer, Ft1405NameTheLabelFix, NUnit4Verifier>
    {
      TestCode = source,
      FixedCode = fixedSource,
    }.RunAsync();

  private static Task VerifyFt1406(string source, string fixedSource) =>
    new CSharpCodeFixTest<
      ItemLabelConfigurationKeyAnalyzer,
      Ft1406RepairItemLabelFix,
      NUnit4Verifier
    >
    {
      TestCode = source,
      FixedCode = fixedSource,
    }.RunAsync();

  [Test]
  public async Task APositionalLabel_IsNamed()
  {
    await VerifyFt1405(
      Consumer(
        """Item.Of<int>("Count").Check(condition: c => c > 0, {|FT1405:"count should be positive"|})"""
      ),
      Consumer(
        """Item.Of<int>("Count").Check(condition: c => c > 0, label: "count should be positive")"""
      )
    );
  }

  [Test]
  public async Task APositionalLabel_BeforeAPositionalArgument_IsNamedInPlace()
  {
    await VerifyFt1405(
      Consumer(
        """Item.Of<int>("Count").Check(c => c > 0, {|FT1405:"count should be positive"|}, 1)"""
      ),
      Consumer("""Item.Of<int>("Count").Check(c => c > 0, label: "count should be positive", 1)""")
    );
  }

  [Test]
  public async Task AColonInALabel_BecomesADot()
  {
    await VerifyFt1406(
      Consumer("""Item.Of<int>({|FT1406:"Raw:Count"|})"""),
      Consumer("""Item.Of<int>("Raw.Count")""")
    );
  }

  [Test]
  public async Task SurroundingWhitespace_IsTrimmed()
  {
    await VerifyFt1406(
      Consumer("""Item.Of<int>({|FT1406:" Count "|})"""),
      Consumer("""Item.Of<int>("Count")""")
    );
  }

  private static string ConsumerWith(string prefix, string declaration) =>
    Consumer(declaration).Replace("Prefix = \"Raw:\"", $"Prefix = {prefix}");

  [Test]
  public async Task ALabelBuiltFromConstants_RepairsTheConstant()
  {
    await VerifyFt1406(
      Consumer("""Item.Of<int>({|FT1406:Prefix + "Count"|})"""),
      ConsumerWith("\"Raw.\"", """Item.Of<int>(Prefix + "Count")""")
    );
  }

  [Test]
  public async Task AnInterpolatedConstantLabel_RepairsItsText()
  {
    await VerifyFt1406(
      ConsumerWith("\"Raw\"", """Item.Of<int>({|FT1406:$"{Prefix}:Count"|})"""),
      ConsumerWith("\"Raw\"", """Item.Of<int>($"{Prefix}.Count")""")
    );
  }

  [Test]
  public async Task AConstantLabelWithSurroundingWhitespace_IsInlinedTrimmed()
  {
    await VerifyFt1406(
      ConsumerWith("\" Raw\"", """Item.Of<int>({|FT1406:Prefix + "Count"|})"""),
      ConsumerWith("\" Raw\"", """Item.Of<int>("RawCount")""")
    );
  }

  private static string WithSharedUse(string source) =>
    source.Replace(
      "public object Count =>",
      "public string Path => Prefix + \"Path\";\n\n        public object Count =>"
    );

  [Test]
  public async Task AConstantSharedWithANonLabelUse_IsLeftAlone_AndTheLabelInlined()
  {
    await VerifyFt1406(
      WithSharedUse(Consumer("""Item.Of<int>({|FT1406:Prefix + "Count"|})""")),
      WithSharedUse(Consumer("""Item.Of<int>("Raw.Count")"""))
    );
  }

  [Test]
  public async Task AConstantReadOnlyByLabelConstants_IsRepaired()
  {
    var source = Consumer("""Item.Of<int>({|FT1406:Section + "Count"|})""")
      .Replace(
        "private const string Prefix = \"Raw:\";",
        "private const string Prefix = \"Raw:\";\n        private const string Section = Prefix + \"Daily:\";"
      );
    var fixedSource = Consumer("""Item.Of<int>(Section + "Count")""")
      .Replace(
        "private const string Prefix = \"Raw:\";",
        "private const string Prefix = \"Raw.\";\n        private const string Section = Prefix + \"Daily.\";"
      );
    await VerifyFt1406(source, fixedSource);
  }
}
