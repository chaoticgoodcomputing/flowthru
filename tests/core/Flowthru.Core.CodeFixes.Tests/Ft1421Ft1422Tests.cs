using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for <see cref="LocalRootAnalyzer"/> and
/// <see cref="Ft1421Ft1422NameTheRootFix"/>: a relative <c>.AtPath</c> literal
/// moves onto <c>LocalRoot.Data</c>, and the removed data root
/// (<c>UseDataRoot</c>, <c>dataRoot:</c>) becomes a binding of that root.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1421Ft1422Tests
{
  private const string Stubs = """
    namespace Flowthru.Data.Catalog
    {
        using System;

        public sealed class LocalRoot
        {
            public static LocalRoot Data { get; } = new();
        }

        public sealed class FileBinding<T> { }

        public abstract class FileFormat<T, TSelf> where TSelf : FileFormat<T, TSelf>
        {
            public FileBinding<T> AtPath(string path) => new();
            public LocalLocation<T> OnLocal(LocalRoot root) => new();
        }

        public sealed class LocalLocation<T>
        {
            public FileBinding<T> At(string path) => new();
        }

        public sealed class JsonFormat<T> : FileFormat<T, JsonFormat<T>> { }

        public sealed class DirectoryBinding<T>
        {
            public DirectoryBinding<T> AtPath(string path) => this;
            public LocalDirectoryLocation<T> OnLocal(LocalRoot root) => new();
        }

        public sealed class LocalDirectoryLocation<T>
        {
            public DirectoryBinding<T> At(string path) => new();
        }

        public sealed class BindingContext
        {
            public BindingContext(object? configuration = null, object? services = null) { }
            public BindingContext WithRoot(LocalRoot root, string directory) => this;
        }
    }

    namespace Flowthru.Hosting
    {
        using Flowthru.Data.Catalog;

        public interface IFlowthruBuilder { }

        public static class FlowthruBuilderExtensions
        {
            public static IFlowthruBuilder BindRoot(
                this IFlowthruBuilder builder, LocalRoot root, string directory) => builder;
        }
    }
    """;

  private static CSharpCodeFixTest<
    LocalRootAnalyzer,
    Ft1421Ft1422NameTheRootFix,
    NUnit4Verifier
  > Test(params (string Before, string After)[] documents)
  {
    var test =
      new CSharpCodeFixTest<LocalRootAnalyzer, Ft1421Ft1422NameTheRootFix, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    for (var i = 0; i < documents.Length; i++)
    {
      test.TestState.Sources.Add(($"/0/Code{i}.cs", documents[i].Before));
      test.FixedState.Sources.Add(($"/0/Code{i}.cs", documents[i].After));
    }
    return test;
  }

  [Test]
  public async Task ARelativeLiteral_MovesOntoTheDataRoot() =>
    await Test(
        (
          """
          using Flowthru.Data.Catalog;

          public class Catalog
          {
              public object Companies => new JsonFormat<int>().{|FT1421:AtPath("_01_Raw/companies.json")|};
          }
          """,
          """
          using Flowthru.Data.Catalog;

          public class Catalog
          {
              public object Companies => new JsonFormat<int>().OnLocal(LocalRoot.Data).At("_01_Raw/companies.json");
          }
          """
        )
      )
      .RunAsync();

  [Test]
  public async Task ARelativeConstant_OnADirectory_MovesOntoTheDataRoot_AddingTheUsing() =>
    await Test(
        (
          """
          using System;

          public class Catalog
          {
              private const string Dir = "orders";
              public object Orders => new Flowthru.Data.Catalog.DirectoryBinding<int>().{|FT1421:AtPath(Dir)|};
          }
          """,
          """
          using System;
          using Flowthru.Data.Catalog;

          public class Catalog
          {
              private const string Dir = "orders";
              public object Orders => new Flowthru.Data.Catalog.DirectoryBinding<int>().OnLocal(LocalRoot.Data).At(Dir);
          }
          """
        )
      )
      .RunAsync();

  [Test]
  public async Task AnInterpolatedPathWithARelativeStart_MovesOntoTheDataRoot() =>
    await Test(
        (
          """
          using Flowthru.Data.Catalog;

          public class Catalog
          {
              public object Shard(string country) => new JsonFormat<int>().{|FT1421:AtPath($"_03_Primary/{country}.json")|};
          }
          """,
          """
          using Flowthru.Data.Catalog;

          public class Catalog
          {
              public object Shard(string country) => new JsonFormat<int>().OnLocal(LocalRoot.Data).At($"_03_Primary/{country}.json");
          }
          """
        )
      )
      .RunAsync();

  [Test]
  public async Task AnAbsolutePath_OrAPathTheCompilerCantRead_IsNotReported() =>
    await new CSharpAnalyzerTest<LocalRootAnalyzer, NUnit4Verifier>
    {
      TestState =
      {
        Sources =
        {
          ("/0/Stubs.cs", Stubs),
          (
            "/0/Code.cs",
            """
            using Flowthru.Data.Catalog;

            public class Catalog
            {
                private readonly string _dir = System.IO.Path.GetTempPath();
                public object Unix => new JsonFormat<int>().AtPath("/srv/companies.json");
                public object Windows => new JsonFormat<int>().AtPath(@"C:\data\companies.json");
                public object Uri => new JsonFormat<int>().AtPath("file:///srv/companies.json");
                public object Computed => new JsonFormat<int>().AtPath(System.IO.Path.Combine(_dir, "a.json"));
                public object Interpolated => new JsonFormat<int>().AtPath($"{_dir}/a.json");
                public object Rooted => new JsonFormat<int>().AtPath($"/srv/{_dir}.json");
            }
            """
          ),
        },
      },
    }.RunAsync();

  [Test]
  public async Task UseDataRoot_BecomesBindRoot() =>
    await Test(
        (
          """
          using Flowthru.Hosting;

          public static class Program
          {
              public static void Configure(IFlowthruBuilder flowthru, string basePath) =>
                  flowthru.{|FT1422:{|CS1061:UseDataRoot|}(System.IO.Path.Combine(basePath, "Data"))|};
          }
          """,
          """
          using Flowthru.Data.Catalog;
          using Flowthru.Hosting;

          public static class Program
          {
              public static void Configure(IFlowthruBuilder flowthru, string basePath) =>
                  flowthru.BindRoot(LocalRoot.Data, System.IO.Path.Combine(basePath, "Data"));
          }
          """
        )
      )
      .RunAsync();

  [Test]
  public async Task ADataRootArgument_BecomesWithRoot() =>
    await Test(
        (
          """
          using Flowthru.Data.Catalog;

          public static class Program
          {
              public static object Context(object configuration, string dir) =>
                  new BindingContext(configuration: configuration, {|FT1422:{|CS1739:dataRoot|}: dir|});
          }
          """,
          """
          using Flowthru.Data.Catalog;

          public static class Program
          {
              public static object Context(object configuration, string dir) =>
                  new BindingContext(configuration: configuration).WithRoot(LocalRoot.Data, dir);
          }
          """
        )
      )
      .RunAsync();

  [Test]
  public async Task FixAll_RewritesEverySiteOfADocument_AddingOneUsing()
  {
    var test = Test(
      (
        """
        using Flowthru.Hosting;

        public static class Program
        {
            public static void Configure(IFlowthruBuilder flowthru, string dir)
            {
                flowthru.{|FT1422:{|CS1061:UseDataRoot|}(dir)|};
                var a = new Flowthru.Data.Catalog.JsonFormat<int>().{|FT1421:AtPath("a.json")|};
                var b = new Flowthru.Data.Catalog.BindingContext({|FT1422:{|CS1739:dataRoot|}: dir|});
            }
        }
        """,
        """
        using Flowthru.Data.Catalog;
        using Flowthru.Hosting;

        public static class Program
        {
            public static void Configure(IFlowthruBuilder flowthru, string dir)
            {
                flowthru.BindRoot(LocalRoot.Data, dir);
                var a = new Flowthru.Data.Catalog.JsonFormat<int>().OnLocal(LocalRoot.Data).At("a.json");
                var b = new Flowthru.Data.Catalog.BindingContext().WithRoot(LocalRoot.Data, dir);
            }
        }
        """
      )
    );
    test.NumberOfFixAllIterations = 1;
    test.CodeFixTestBehaviors = CodeFixTestBehaviors.SkipFixAllInDocumentCheck;
    await test.RunAsync();
  }
}
