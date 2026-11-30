using System.Xml.Serialization;
using Flowthru.Data.Schema;

namespace Flowthru.Extensions.Xml.Tests.Fixtures;

/// <summary>
/// Simple XML-serializable type used by the singleton + directory
/// adapter tests. Decorated with the <see cref="XmlRootAttribute"/>
/// the framework's <see cref="XmlSerializer"/> requires.
/// </summary>
[XmlRoot("TestItem")]
public class XmlTestItem : IStructuredSerializable
{
  public string Name { get; set; } = "";
  public int Count { get; set; }
}

/// <summary>
/// An XML document whose members are C# <c>required</c>, one renamed by
/// <see cref="XmlElementAttribute"/> and one carried as an attribute.
/// </summary>
[XmlRoot("RequiredItem")]
public class XmlRequiredItem : IStructuredSerializable
{
  [XmlAttribute("id")]
  public required int Id { get; set; }

  [XmlElement("display-name")]
  public required string Name { get; set; }

  public required int Count { get; set; }

  public string? Note { get; set; }
}
