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

/// <summary>A pet, written as whichever element names its kind.</summary>
public class XmlPet
{
  public string Name { get; set; } = "";
}

/// <summary>A cat.</summary>
public class XmlCat : XmlPet;

/// <summary>A dog.</summary>
public class XmlDog : XmlPet;

/// <summary>
/// A required member carried as an XML choice: several
/// <see cref="XmlElementAttribute"/>s, any one of which satisfies it.
/// </summary>
[XmlRoot("Owner")]
public class XmlChoiceItem : IStructuredSerializable
{
  [XmlElement("Cat", typeof(XmlCat))]
  [XmlElement("Dog", typeof(XmlDog))]
  public required XmlPet Pet { get; set; }
}
