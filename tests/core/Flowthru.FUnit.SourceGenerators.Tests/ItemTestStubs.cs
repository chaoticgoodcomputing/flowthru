namespace FUnit.SourceGenerators.Tests;

/// <summary>
/// In-source stand-ins for the Core and FUnit types the item-test analyzer
/// (ADR 0015) keys on, under their real fully-qualified names. The marker
/// interfaces <c>[FlowthruSchema]</c> would generate are implemented by hand.
/// </summary>
internal static class ItemTestStubs
{
  public const string Source = """
    #nullable enable
    using System;
    using System.Collections.Generic;

    namespace Flowthru.Data.Schema
    {
      public interface IFlatSchema { }
      public interface INestedSchema { }
      public interface ITextSerializable { }
      public interface IStructuredSerializable { }
      public interface IBinarySerializable { }
    }

    namespace Flowthru.Data.Quality
    {
      public static class BuiltinChecks
      {
        public const string ShouldExist = "should exist";
        public const string ShouldConformToSchema = "should conform to the schema";
        public const string EveryRowShouldDeserialize = "every row should deserialize";
      }

      public sealed class DatasetMetrics<TRow>
      {
        public DatasetCondition<TRow> RowCount() => null!;
      }

      public sealed class DatasetCondition<TRow> { }

      public class CheckResult
      {
        public bool Failed => false;
      }

      public class ItemReport
      {
        public CheckResult this[string label] => null!;
        public bool Passed(string label) => false;
        public bool Failed(string label) => false;
        public bool Skipped(string label) => false;
        public bool FailedOnly(string label) => false;
        public T Observed<T>(string label) => default!;
      }

      public sealed class ItemReport<TRow> : ItemReport
      {
        public new CheckResult this[string label] => null!;
      }
    }

    namespace Flowthru.Data.Catalog
    {
      using Flowthru.Data.Quality;
      using Flowthru.Data.Schema;

      public interface IItem<T> { }

      public sealed class SingleEnvironment { }

      public sealed class BindingBuilder<T> { public object Memory() => null!; }

      public sealed class ItemAnchor<T, TEnv>
      {
        public ItemAnchor<T, TEnv> Check(Func<T, bool> condition, string label, string? id = null) => this;
        public ItemAnchor<T, TEnv> Bind(Func<BindingBuilder<T>, object> bind) => this;
        public ItemAnchor<T, TEnv> Observe<TValue>(Func<T, TValue> metric, string label) => this;
        public ItemAnchor<T, TEnv> CheckGroup(
          int at,
          Func<ItemAnchor<T, SingleEnvironment>, ItemAnchor<T, SingleEnvironment>> group) => this;
      }

      public static class ItemAnchorCheckExtensions
      {
        public static ItemAnchor<IEnumerable<TRow>, TEnv> CheckEach<TRow, TEnv>(
          this ItemAnchor<IEnumerable<TRow>, TEnv> item, Func<TRow, bool> condition, string label) => item;

        public static ItemAnchor<IEnumerable<TRow>, TEnv> Check<TRow, TEnv>(
          this ItemAnchor<IEnumerable<TRow>, TEnv> item,
          Func<DatasetMetrics<TRow>, DatasetCondition<TRow>> condition,
          string label) => item;
      }

      public static class Item
      {
        public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => null!;
      }

      public abstract class CatalogAbstract
      {
        protected IItem<T> Declare<T, TEnv>(ItemAnchor<T, TEnv> anchor) => null!;
      }

      [Flags]
      public enum FixtureShapes { Rows = 1, Value = 2 }

      [AttributeUsage(AttributeTargets.Class, Inherited = false)]
      public sealed class FixtureHoldsAttribute : Attribute
      {
        public FixtureHoldsAttribute(FixtureShapes shapes, params Type[] schemaInterfaces) { }
        public string? Requirement { get; set; }
      }

      [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
      public abstract class FixtureAttribute : Attribute
      {
        protected FixtureAttribute(string path, string sourceFilePath) { }
      }

      [FixtureHolds(FixtureShapes.Rows | FixtureShapes.Value, typeof(IStructuredSerializable),
        Requirement = "a [FlowthruSchema] record")]
      public sealed class JsonFixtureAttribute : FixtureAttribute
      {
        public JsonFixtureAttribute(string path, string sourceFilePath = "") : base(path, sourceFilePath) { }
      }

      [FixtureHolds(FixtureShapes.Rows, typeof(IFlatSchema), typeof(ITextSerializable),
        Requirement = "a flat [FlowthruSchema] record")]
      public sealed class CsvFixtureAttribute : FixtureAttribute
      {
        public CsvFixtureAttribute(string path, string sourceFilePath = "") : base(path, sourceFilePath) { }
        public string[]? NullValues { get; set; }
      }

      // The format extensions' fixtures, as each declares its rule.
      [FixtureHolds(FixtureShapes.Rows, typeof(IFlatSchema), typeof(ITextSerializable),
        Requirement = "a flat [FlowthruSchema] record")]
      public sealed class ExcelFixtureAttribute : FixtureAttribute
      {
        public ExcelFixtureAttribute(string path, string sourceFilePath = "") : base(path, sourceFilePath) { }
        public string Sheet { get; set; } = "Sheet1";
      }

      [FixtureHolds(FixtureShapes.Rows, typeof(IFlatSchema), typeof(IBinarySerializable),
        Requirement = "a flat [FlowthruSchema] record")]
      public sealed class ParquetFixtureAttribute : FixtureAttribute
      {
        public ParquetFixtureAttribute(string path, string sourceFilePath = "") : base(path, sourceFilePath) { }
      }

      [FixtureHolds(FixtureShapes.Value, typeof(IStructuredSerializable),
        Requirement = "a [FlowthruSchema] record")]
      public sealed class XmlFixtureAttribute : FixtureAttribute
      {
        public XmlFixtureAttribute(string path, string sourceFilePath = "") : base(path, sourceFilePath) { }
      }
    }

    namespace Flowthru.Step.Testing
    {
      using Flowthru.Data.Quality;

      public sealed class FUnitItemTestsAttribute : Attribute
      {
        public FUnitItemTestsAttribute(string itemName) { }
      }

      [AttributeUsage(AttributeTargets.Method)]
      public sealed class FUnitItemTestAttribute : Attribute { }

      public abstract class CheckOutcomeAttribute : Attribute
      {
        private protected CheckOutcomeAttribute(string label) { }
      }

      [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
      public sealed class FailsAttribute : CheckOutcomeAttribute { public FailsAttribute(string label) : base(label) { } }

      [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
      public sealed class PassesAttribute : CheckOutcomeAttribute { public PassesAttribute(string label) : base(label) { } }

      [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
      public sealed class SkipsAttribute : CheckOutcomeAttribute { public SkipsAttribute(string label) : base(label) { } }

      [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
      public sealed class FailsToLoadAttribute : Attribute { public FailsToLoadAttribute(string messageContaining = null) { } }

      public class FUnitCatalogContext
      {
        protected ItemReport<TRow> Evaluate<TRow>(IEnumerable<TRow> rows) => null!;
      }
    }

    namespace Sample
    {
      using Flowthru.Data.Schema;

      public sealed class Company
        : IFlatSchema, ITextSerializable, IStructuredSerializable, IBinarySerializable
      {
        public Company(string id, decimal rating) { Id = id; Rating = rating; }
        public string Id { get; }
        public decimal Rating { get; }
      }

      public sealed class Order : INestedSchema, IStructuredSerializable
      {
        public Order(string id, Company buyer) { Id = id; Buyer = buyer; }
        public string Id { get; }
        public Company Buyer { get; }
      }
    }
    """;
}
