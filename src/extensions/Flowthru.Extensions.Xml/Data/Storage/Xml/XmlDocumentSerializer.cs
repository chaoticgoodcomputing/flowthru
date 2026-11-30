using System.Collections;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;

namespace Flowthru.Data.Storage.Xml;

/// <summary>
/// <see cref="XmlSerializer"/> for <typeparamref name="T"/>, extended to the
/// read-only collections an item schema uses (FT1005):
/// <c>IReadOnlyList&lt;E&gt;</c>, <c>IReadOnlyCollection&lt;E&gt;</c>,
/// <c>IEnumerable&lt;E&gt;</c> and <see cref="ImmutableArray{T}"/>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="XmlSerializer"/> rejects an interface-typed member when it is
/// built and writes an <see cref="ImmutableArray{T}"/> it can't read back. So
/// those top-level members are hidden from it (an <c>XmlIgnore</c> override)
/// and written beside its output, each as the element an <c>E[]</c> member
/// would produce: <c>&lt;Tags&gt;&lt;int&gt;1&lt;/int&gt;&lt;/Tags&gt;</c>,
/// named by <see cref="XmlArrayAttribute"/> or
/// <see cref="XmlElementAttribute"/> when present. A null collection (or a
/// <c>default</c> <see cref="ImmutableArray{T}"/>) is written
/// <c>xsi:nil</c> and read back as null (<c>default</c>).
/// </para>
/// <para>
/// Only <typeparamref name="T"/>'s own members are handled; a read-only
/// collection on a nested record still fails when the serializer is built.
/// </para>
/// </remarks>
internal sealed class XmlDocumentSerializer<T>
{
  private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

  private static readonly Lazy<XmlDocumentSerializer<T>> Cached = new(() => new());

  /// <summary>
  /// The serializer for <typeparamref name="T"/>, built once (the overrides
  /// make <see cref="XmlSerializer"/> generate an assembly per instance).
  /// </summary>
  public static XmlDocumentSerializer<T> Instance => Cached.Value;

  private readonly XmlSerializer _serializer;
  private readonly IReadOnlyList<CollectionMember> _members;

  private XmlDocumentSerializer()
  {
    _members = typeof(T)
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p =>
        p.CanRead
        && p.CanWrite
        && p.GetIndexParameters().Length == 0
        && !p.IsDefined(typeof(XmlIgnoreAttribute), inherit: true)
      )
      .Select(CollectionMember.For)
      .OfType<CollectionMember>()
      .ToList();

    if (_members.Count == 0)
    {
      _serializer = new XmlSerializer(typeof(T));
      return;
    }

    var overrides = new XmlAttributeOverrides();
    foreach (var member in _members)
      overrides.Add(
        member.Property.DeclaringType!,
        member.Property.Name,
        new XmlAttributes { XmlIgnore = true }
      );
    _serializer = new XmlSerializer(typeof(T), overrides);
  }

  public void Serialize(Stream stream, T data)
  {
    if (_members.Count == 0)
    {
      _serializer.Serialize(stream, data);
      return;
    }

    var document = new XDocument();
    using (var writer = document.CreateWriter())
      _serializer.Serialize(writer, data);

    foreach (var member in _members)
      document.Root!.Add(member.Write(member.Property.GetValue(data)));

    using var xmlWriter = XmlWriter.Create(stream, new XmlWriterSettings { Indent = true });
    document.Save(xmlWriter);
  }

  public T? Deserialize(XDocument document)
  {
    var captured = new List<(CollectionMember Member, XElement Element)>();
    if (document.Root is { } root)
    {
      foreach (var member in _members)
      {
        var element = root.Elements().FirstOrDefault(e => e.Name.LocalName == member.ElementName);
        if (element is null)
          continue;
        element.Remove();
        captured.Add((member, element));
      }
    }

    T? value;
    using (var reader = document.CreateReader())
      value = (T?)_serializer.Deserialize(reader);

    if (value is not null)
    {
      foreach (var (member, element) in captured)
        member.Property.SetValue(value, member.Read(element));
    }
    return value;
  }

  private sealed class CollectionMember
  {
    private static readonly XmlSerializerNamespaces NoNamespaces = Empty();

    private readonly XmlSerializer _items;
    private readonly Type _elementType;
    private readonly bool _isImmutableArray;

    private CollectionMember(PropertyInfo property, Type elementType, bool isImmutableArray)
    {
      Property = property;
      _elementType = elementType;
      _isImmutableArray = isImmutableArray;
      ElementName = NameOr(
        property.GetCustomAttribute<XmlArrayAttribute>()?.ElementName
          ?? property.GetCustomAttribute<XmlElementAttribute>()?.ElementName,
        property.Name
      );
      _items = new XmlSerializer(elementType.MakeArrayType(), new XmlRootAttribute(ElementName));
    }

    public PropertyInfo Property { get; }

    public string ElementName { get; }

    public static CollectionMember? For(PropertyInfo property)
    {
      var type = property.PropertyType;
      if (!type.IsGenericType)
        return null;
      var definition = type.GetGenericTypeDefinition();
      var element = type.GetGenericArguments()[0];
      if (definition == typeof(ImmutableArray<>))
        return new CollectionMember(property, element, isImmutableArray: true);
      if (
        definition == typeof(IReadOnlyList<>)
        || definition == typeof(IReadOnlyCollection<>)
        || definition == typeof(IEnumerable<>)
      )
        return new CollectionMember(property, element, isImmutableArray: false);
      return null;
    }

    public XElement Write(object? value)
    {
      if (value is null || (_isImmutableArray && IsDefaultImmutableArray(value)))
        return new XElement(
          ElementName,
          new XAttribute(XNamespace.Xmlns + "xsi", Xsi),
          new XAttribute(Xsi + "nil", "true")
        );

      var items = ((IEnumerable)value).Cast<object?>().ToList();
      var array = Array.CreateInstance(_elementType, items.Count);
      for (var i = 0; i < items.Count; i++)
        array.SetValue(items[i], i);

      var holder = new XDocument();
      using (var writer = holder.CreateWriter())
        _items.Serialize(writer, array, NoNamespaces);
      return holder.Root!;
    }

    public object? Read(XElement element)
    {
      if ((string?)element.Attribute(Xsi + "nil") == "true")
        return null;
      using var reader = element.CreateReader();
      var array = (Array)_items.Deserialize(reader)!;
      return typeof(CollectionMember)
        .GetMethod(
          _isImmutableArray ? nameof(ToImmutableArray) : nameof(ToReadOnlyList),
          BindingFlags.NonPublic | BindingFlags.Static
        )!
        .MakeGenericMethod(_elementType)
        .Invoke(null, [array]);
    }

    private static ImmutableArray<TElement> ToImmutableArray<TElement>(TElement[] items) =>
      ImmutableArray.Create(items);

    private static ReadOnlyCollection<TElement> ToReadOnlyList<TElement>(TElement[] items) =>
      Array.AsReadOnly(items);

    private static bool IsDefaultImmutableArray(object value) =>
      (bool)value.GetType().GetProperty(nameof(ImmutableArray<int>.IsDefault))!.GetValue(value)!;

    private static string NameOr(string? name, string fallback) =>
      string.IsNullOrEmpty(name) ? fallback : name;

    private static XmlSerializerNamespaces Empty()
    {
      var namespaces = new XmlSerializerNamespaces();
      namespaces.Add("", "");
      return namespaces;
    }
  }
}
