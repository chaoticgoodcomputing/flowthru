using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Flowthru.Extensions.Python.SourceGenerators;

/// <summary>
/// Reads <c>@step</c>-decorated functions out of Python source text.
/// </summary>
/// <remarks>
/// A step names its schemas in the decorator, or leaves them out and lets its annotations
/// name them. The worker reads the same names from the live function at pre-flight
/// (<c>_annotated_schemas</c> in <c>flowthru_worker.py</c>); keep the two in step.
/// </remarks>
internal static class PythonStepParser
{
  private static readonly Regex _decorator =
    new(@"^[ \t]*(@(?:\w+\.)*step\s*)\(", RegexOptions.Multiline);
  private static readonly Regex _function = new(@"\bdef\s+(\w+)\s*\(");
  private static readonly Regex _name = new(@"^[A-Za-z_][\w.]*$");
  private static readonly string[] _positional = { "inputs", "outputs", "services", "cacheable" };

  /// <summary>Every decorated function in <paramref name="source"/>, in order.</summary>
  public static IEnumerable<ParsedStep> Parse(string source)
  {
    foreach (Match decorator in _decorator.Matches(source))
    {
      var open = decorator.Index + decorator.Length - 1;
      var arguments = SplitGroup(source, open, out var close);
      if (arguments is null)
        continue;

      // The decorated def is the first one after the decorator's closing paren.
      var function = _function.Match(source, close + 1);
      if (!function.Success)
        continue;
      var parameters = SplitGroup(source, function.Index + function.Length - 1, out var end);
      if (parameters is null)
        continue;

      var byName = new Dictionary<string, string>(StringComparer.Ordinal);
      for (var i = 0; i < arguments.Count; i++)
      {
        var equals = IndexOfTopLevel(arguments[i], '=');
        if (equals >= 0)
          byName[arguments[i].Substring(0, equals).Trim()] = arguments[i]
            .Substring(equals + 1)
            .Trim();
        else if (i < _positional.Length)
          byName[_positional[i]] = arguments[i];
      }

      var start = decorator.Groups[1].Index;
      yield return new ParsedStep(
        function.Groups[1].Value,
        byName.TryGetValue("inputs", out var inputs) ? ParseSchemaList(inputs) : null,
        byName.TryGetValue("outputs", out var outputs) ? ParseSchemaList(outputs) : null,
        byName.TryGetValue("cacheable", out var cacheable) && cacheable == "True",
        ParseParameters(parameters),
        ParseReturn(source, end + 1),
        start,
        close + 1 - start
      );
    }
  }

  /// <summary>
  /// The names in a decorator argument: <c>["A", "B"]</c>, <c>"A"</c>, <c>[A, module.B]</c>
  /// or <c>None</c> for none.
  /// </summary>
  private static List<string> ParseSchemaList(string raw)
  {
    var result = new List<string>();
    foreach (Match m in Regex.Matches(raw, @"""([^""]+)""|([A-Za-z_][A-Za-z0-9_\.]*)"))
    {
      if (m.Groups[1].Success)
      {
        if (!string.IsNullOrWhiteSpace(m.Groups[1].Value))
          result.Add(m.Groups[1].Value);
      }
      else if (m.Value is not ("None" or "True" or "False"))
        result.Add(LastSegment(m.Value));
    }
    return result;
  }

  private static List<ParsedParameter> ParseParameters(List<string> pieces)
  {
    var result = new List<ParsedParameter>();
    foreach (var piece in pieces)
    {
      if (piece == "/")
        continue;
      // *args, or the bare * before keyword-only parameters: nothing after it is an input.
      if (piece.StartsWith("*", StringComparison.Ordinal))
        break;

      var equals = IndexOfTopLevel(piece, '=');
      var declaration = equals < 0 ? piece : piece.Substring(0, equals);
      var colon = IndexOfTopLevel(declaration, ':');
      result.Add(
        new ParsedParameter(
          (colon < 0 ? declaration : declaration.Substring(0, colon)).Trim(),
          colon < 0 ? null : SchemaNameOf(declaration.Substring(colon + 1)),
          equals >= 0
        )
      );
    }
    return result;
  }

  /// <summary>Names in a <c>-&gt; ...:</c> clause, or null when the function has none.</summary>
  private static List<string>? ParseReturn(string source, int start)
  {
    while (start < source.Length && char.IsWhiteSpace(source[start]))
      start++;
    if (string.CompareOrdinal(source, start, "->", 0, 2) != 0)
      return null;

    var rest = source.Substring(start + 2);
    var colon = IndexOfTopLevel(rest, ':');
    if (colon < 0)
      return null;
    var annotation = Unquote(rest.Substring(0, colon));
    if (annotation == "None")
      return new List<string>();

    var bracket = annotation.IndexOf('[');
    if (bracket > 0 && LastSegment(annotation.Substring(0, bracket).Trim()) is "tuple" or "Tuple")
      return SplitGroup(annotation, bracket, out _)?.Select(SchemaNameOf).ToList();
    return new List<string> { SchemaNameOf(annotation) };
  }

  /// <summary><c>frames.Foo</c> is <c>Foo</c>; a type that isn't a plain name is kept as written.</summary>
  private static string SchemaNameOf(string annotation)
  {
    annotation = Unquote(annotation);
    return _name.IsMatch(annotation) ? LastSegment(annotation) : annotation;
  }

  private static string Unquote(string text)
  {
    text = text.Trim();
    return text.Length >= 2 && text[0] is '"' or '\'' && text[text.Length - 1] == text[0]
      ? text.Substring(1, text.Length - 2).Trim()
      : text;
  }

  private static string LastSegment(string dotted) => dotted.Substring(dotted.LastIndexOf('.') + 1);

  // ── Scanning ──────────────────────────────────────────────────────────

  /// <summary>
  /// Splits the bracketed group that opens at <paramref name="open"/> on its own commas,
  /// dropping comments. Returns null when the group never closes.
  /// </summary>
  private static List<string>? SplitGroup(string text, int open, out int close)
  {
    var pieces = new List<string>();
    var piece = new StringBuilder();
    var depth = 0;
    for (var i = open; i < text.Length; )
    {
      var length = TokenLength(text, i);
      var c = text[i];
      if (c is '(' or '[' or '{' && depth++ == 0)
      {
        i++;
        continue;
      }
      if (c is ')' or ']' or '}' && --depth == 0)
      {
        Finish();
        close = i;
        return pieces;
      }
      if (c == ',' && depth == 1)
        Finish();
      else if (c != '#')
        piece.Append(text, i, length);
      i += length;
    }
    close = -1;
    return null;

    void Finish()
    {
      var value = piece.ToString().Trim();
      if (value.Length > 0)
        pieces.Add(value);
      piece.Clear();
    }
  }

  private static int IndexOfTopLevel(string text, char wanted)
  {
    var depth = 0;
    for (var i = 0; i < text.Length; i += TokenLength(text, i))
    {
      var c = text[i];
      if (depth == 0 && c == wanted)
        return i;
      if (c is '(' or '[' or '{')
        depth++;
      else if (c is ')' or ']' or '}')
        depth--;
    }
    return -1;
  }

  /// <summary>
  /// How far to step from <paramref name="i"/>: past a whole string literal or comment, so
  /// the punctuation inside isn't read as syntax, and otherwise one character.
  /// </summary>
  private static int TokenLength(string text, int i)
  {
    var c = text[i];
    if (c == '#')
    {
      var newline = text.IndexOf('\n', i);
      return (newline < 0 ? text.Length : newline) - i;
    }
    if (c is not ('"' or '\''))
      return 1;

    var quote = new string(c, 3);
    if (string.CompareOrdinal(text, i, quote, 0, 3) != 0)
      quote = c.ToString();
    for (var j = i + quote.Length; j < text.Length; j++)
    {
      if (text[j] == '\\')
        j++;
      else if (string.CompareOrdinal(text, j, quote, 0, quote.Length) == 0)
        return j + quote.Length - i;
    }
    return text.Length - i;
  }
}

/// <summary>A decorated function as written. Null names mean the decorator left them out.</summary>
internal sealed record ParsedStep(
  string FunctionName,
  List<string>? Inputs,
  List<string>? Outputs,
  bool Cacheable,
  List<ParsedParameter> Parameters,
  List<string>? Returns,
  int DecoratorStart,
  int DecoratorLength
);

/// <summary>A positional parameter, and the schema its annotation names if it has one.</summary>
internal sealed record ParsedParameter(string Name, string? Schema, bool HasDefault);
