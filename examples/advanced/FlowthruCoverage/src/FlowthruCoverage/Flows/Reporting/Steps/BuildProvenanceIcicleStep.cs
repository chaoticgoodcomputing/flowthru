using Flowthru.Step;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
using FlowthruCoverage.Catalogs._04_Reporting.Schemas;
using FlowthruCoverage.Flows.Coverage.Steps;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Reporting.Steps;

/// <summary>
/// Builds the per-library icicle hierarchy (Project → Directory → File → Method)
/// from the canonical fact table. Every node's counts are
/// <see cref="CoverageDefinition.Count"/> of the lines under it, so a library's
/// node equals its <see cref="LibraryCoverageRow"/>.
/// </summary>
/// <remarks>
/// <para>
/// Every file the library owns in the staged tree gets a node, in one of the
/// states of <see cref="CoverageStates"/>: <c>measured</c> files carry counts;
/// a file no report measured is <c>unmeasured</c>; a file without coverable lines
/// is excluded (by a runsettings glob, or by an exclusion attribute its source
/// applies) or has nothing to cover. None of those is ever a 0% node. Method
/// nodes exist only for measured code.
/// </para>
/// </remarks>
[FlowthruStep]
public static class BuildProvenanceIcicleStep
{
  public static Func<
    (IEnumerable<LineFact>, IEnumerable<LibraryCoverageRow>, IEnumerable<SrcInventoryEntry>),
    IEnumerable<ProvenanceIcicleNode>
  > Create()
  {
    return inputs =>
    {
      var (factRows, libraryRows, inventory) = inputs;
      var libraries = libraryRows
        .Where(l => l.State != CoverageStates.NoCode)
        .ToDictionary(l => l.Library, StringComparer.Ordinal);
      var facts = factRows.Where(f => libraries.ContainsKey(f.Library)).ToList();
      var byFile = facts.ToLookup(f => (f.Library, f.RelativePath));

      var nodes = new List<ProvenanceIcicleNode>();
      foreach (var library in libraries.Values.OrderBy(l => l.Library, StringComparer.Ordinal))
      {
        var name = library.Library;
        var measured = library.State == CoverageStates.Measured;
        ProvenanceIcicleNode Node(
          string id,
          string parent,
          string label,
          string level,
          string state,
          int size,
          CoverageCounts c,
          string excludedBy = ""
        ) =>
          new()
          {
            RunId = library.RunId,
            Id = id,
            ParentId = parent,
            Label = label,
            Level = level,
            State = state,
            ExcludedBy = excludedBy,
            Size = size,
            TotalLines = c.Lines,
            UnitCovered = c.Unit,
            IntegrationCovered = c.Integration,
            PeerCovered = c.Peer,
            CombinedCovered = c.Combined,
            BranchesValid = c.BranchesValid,
            UnitBranchesCovered = c.UnitBranches,
            CombinedBranchesCovered = c.CombinedBranches,
            UnitMeasured = library.UnitState == CoverageStates.Measured,
            IntegrationMeasured = library.IntegrationState == CoverageStates.Measured,
          };

        // Files: every inventory file the library owns, plus any file a fact names.
        var inventoryFiles = inventory
          .Where(i => i.AssemblyName == name)
          .ToDictionary(i => i.RelativePath.Replace('\\', '/'), StringComparer.Ordinal);
        var paths = inventoryFiles
          .Keys.Concat(facts.Where(f => f.Library == name).Select(f => f.RelativePath))
          .Distinct(StringComparer.Ordinal)
          .OrderBy(p => p, StringComparer.Ordinal);

        var files = new List<ProvenanceIcicleNode>();
        foreach (var path in paths)
        {
          var lines = byFile[(name, path)].ToList();
          var entry = inventoryFiles.GetValueOrDefault(path);
          var state = CoverageStates.OfFile(
            lines.Count > 0,
            entry?.ExcludedByFile ?? "",
            entry?.ExcludeAttributes ?? "",
            measured
          );
          var c = CoverageDefinition.Count(lines);
          var size =
            state == CoverageStates.Measured ? c.Lines
            : state == CoverageStates.Unmeasured ? entry?.TotalLines ?? 0
            : 0;
          // A measured file can still apply exclusion attributes to some members.
          var excludedBy =
            state == CoverageStates.ExcludedByFile
              ? entry!.ExcludedByFile
              : entry?.ExcludeAttributes ?? "";
          var (parent, label) = ResolveFileParent(name, path);
          var fileId = $"{name}::{path}";
          files.Add(Node(fileId, parent, label, "File", state, size, c, excludedBy));

          foreach (
            var method in lines.GroupBy(f => (f.OwnerClass, f.OwnerMethod, f.OwnerSignature))
          )
          {
            var mc = CoverageDefinition.Count(method);
            nodes.Add(
              Node(
                $"{fileId}::{method.Key.OwnerClass}.{method.Key.OwnerMethod}{method.Key.OwnerSignature}",
                fileId,
                MethodLabel(
                  method.Key.OwnerClass,
                  method.Key.OwnerMethod,
                  method.Key.OwnerSignature
                ),
                "Method",
                CoverageStates.Measured,
                mc.Lines,
                mc
              )
            );
          }
        }
        nodes.AddRange(files);

        // Directories: roll files up, deepest first.
        var parents = new Dictionary<string, string>(StringComparer.Ordinal);
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in files)
          RecordDirectoryChain(f.ParentId, parents, labels);
        var children = files.Select(f => (f.ParentId, Node: f)).ToList();
        var rolled = new Dictionary<string, ProvenanceIcicleNode>(StringComparer.Ordinal);
        foreach (var dir in parents.Keys.OrderByDescending(id => id.Count(ch => ch == '/')))
        {
          var under = children
            .Where(c => c.ParentId == dir)
            .Select(c => c.Node)
            .Concat(parents.Where(kv => kv.Value == dir).Select(kv => rolled[kv.Key]))
            .ToList();
          rolled[dir] = Node(
            dir,
            parents[dir],
            labels[dir],
            "Directory",
            RollUpState(under),
            under.Sum(n => n.Size),
            Sum(under)
          );
        }
        nodes.AddRange(rolled.Values);

        var top = files
          .Where(f => f.ParentId == name)
          .Concat(parents.Where(kv => kv.Value == name).Select(kv => rolled[kv.Key]))
          .ToList();
        nodes.Add(
          Node(
            name,
            "",
            name,
            "Project",
            library.State,
            top.Sum(n => n.Size),
            CoverageDefinition.Count(facts.Where(f => f.Library == name))
          )
        );
      }

      return nodes
        .OrderBy(n => LevelOrder(n.Level))
        .ThenBy(n => n.Id, StringComparer.Ordinal)
        .ToList();
    };
  }

  /// <summary>
  /// A method's label: <c>Class.Method(args)</c>; an async or iterator body has no
  /// signature; an ordinal body says its overload is unresolved.
  /// </summary>
  internal static string MethodLabel(string ownerClass, string method, string signature)
  {
    var shortClass = ShortClassName(ownerClass);
    var name = signature.StartsWith('#')
      ? $"{method} [overload unresolved, ordinal {signature[1..]}]"
      : method + signature;
    return shortClass.Length > 0 ? $"{shortClass}.{name}" : name;
  }

  private static int LevelOrder(string level) =>
    level switch
    {
      "Project" => 0,
      "Directory" => 1,
      "File" => 2,
      _ => 3,
    };

  private static string RollUpState(List<ProvenanceIcicleNode> children) =>
    children.Any(c => c.State == CoverageStates.Measured) ? CoverageStates.Measured
    : children.Select(c => c.State).Distinct().Count() == 1 ? children[0].State
    : children.Any(c => c.State == CoverageStates.Unmeasured) ? CoverageStates.Unmeasured
    : CoverageStates.NoCoverableLines;

  private static CoverageCounts Sum(IEnumerable<ProvenanceIcicleNode> nodes) =>
    nodes.Aggregate(
      new CoverageCounts(),
      (acc, n) =>
        acc.Add(
          new CoverageCounts(
            n.TotalLines,
            n.UnitCovered,
            n.IntegrationCovered,
            n.PeerCovered,
            n.CombinedCovered,
            n.BranchesValid,
            n.UnitBranchesCovered,
            0,
            n.CombinedBranchesCovered,
            0
          )
        )
    );

  // ── Path / id helpers ──────────────────────────────────────────────

  private static (string ParentId, string Label) ResolveFileParent(
    string library,
    string relativePath
  )
  {
    var lastSlash = relativePath.LastIndexOf('/');
    return lastSlash < 0
      ? (library, relativePath)
      : ($"{library}::{relativePath[..lastSlash]}/", relativePath[(lastSlash + 1)..]);
  }

  private static void RecordDirectoryChain(
    string startId,
    Dictionary<string, string> directoryParents,
    Dictionary<string, string> directoryLabels
  )
  {
    var current = startId;
    while (true)
    {
      var idx = current.IndexOf("::", StringComparison.Ordinal);
      if (idx < 0 || directoryParents.ContainsKey(current))
        return;

      var library = current[..idx];
      var dirPath = current[(idx + 2)..].TrimEnd('/');
      var lastSlash = dirPath.LastIndexOf('/');
      var (parent, label) =
        lastSlash < 0
          ? (library, dirPath)
          : ($"{library}::{dirPath[..lastSlash]}/", dirPath[(lastSlash + 1)..]);

      directoryParents[current] = parent;
      directoryLabels[current] = label;
      current = parent;
    }
  }

  private static string ShortClassName(string fullyQualified)
  {
    var lastDot = fullyQualified.LastIndexOf('.');
    return lastDot >= 0 ? fullyQualified[(lastDot + 1)..] : fullyQualified;
  }

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildProvenanceIcicleStep"/>.</summary>
  public class Tests : FUnitContext
  {
    internal static LineFact Fact(
      string relative,
      int line,
      string coveredBy,
      string method = "M",
      string library = "Pkg"
    ) =>
      BuildMethodCoverageStep.Tests.Fact(
        $"{library}.{Path.GetFileNameWithoutExtension(relative)}",
        method,
        line,
        coveredBy,
        library: library
      ) with
      {
        RepoPath = $"src/core/{library}/{relative}",
        RelativePath = relative,
      };

    internal static LibraryCoverageRow Library(
      LineFact[] facts,
      string name = "Pkg",
      bool unit = true,
      bool examples = true,
      string state = "measured"
    ) =>
      BuildLibraryCoverageStep
        .Create()(
          (
            facts,
            unit ? [BuildLibraryCoverageStep.Tests.Unit(name, 0, 0)] : [],
            [BuildLineFactsStep.Tests.Library(name, hasCode: state != "no-code")],
            Catalogs.Catalog.Fixtures.Record(examples: examples),
            []
          )
        )
        .Single();

    private List<ProvenanceIcicleNode> Build(LineFact[] facts, params SrcInventoryEntry[] files) =>
      Invoke(BuildProvenanceIcicleStep.Create(), (facts, new[] { Library(facts) }, files)).ToList();

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void MethodNode_CountsItsLinesByProvenance()
    {
      var method = Build(
          [Fact("A.cs", 1, "Pkg.Tests|Ex"), Fact("A.cs", 2, "Peer.Tests"), Fact("A.cs", 3, "")]
        )
        .Single(n => n.Level == "Method");

      Assert.That(
        (
          method.TotalLines,
          method.UnitCovered,
          method.IntegrationCovered,
          method.PeerCovered,
          method.CombinedCovered
        ),
        Is.EqualTo((3, 1, 1, 1, 2))
      );
      Assert.That(method.Label, Is.EqualTo("A.M()"));
    }

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void DirectoriesAndProject_RollUpTheirFiles()
    {
      var facts = new[]
      {
        Fact("Sub/Top.cs", 1, "Pkg.Tests"),
        Fact("Sub/Top.cs", 2, ""),
        Fact("Sub/Inner/Deep.cs", 1, "Ex"),
      };
      var nodes = Build(facts);

      var sub = nodes.Single(n => n.Level == "Directory" && n.Label == "Sub");
      Assert.That(
        (sub.TotalLines, sub.CombinedCovered, sub.UnitCovered, sub.IntegrationCovered, sub.Size),
        Is.EqualTo((3, 2, 1, 1, 3))
      );
      var project = nodes.Single(n => n.Level == "Project");
      Assert.That((project.TotalLines, project.CombinedCovered), Is.EqualTo((3, 2)));
      var ids = nodes.Select(n => n.Id).ToHashSet();
      Assert.That(nodes.Where(n => n.Level != "Project").All(n => ids.Contains(n.ParentId)));
    }

    /// <summary>Files without coverable lines are excluded or empty, never 0%: they have no size and no methods.</summary>
    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void FilesWithoutLines_CarryTheirStateAndNoSize()
    {
      var nodes = Build(
        [Fact("A.cs", 1, "Pkg.Tests")],
        BuildLineFactsStep.Tests.File("Pkg", "A.cs"),
        BuildLineFactsStep.Tests.File("Pkg", "Marker.cs", attributes: "ExcludeFromCodeCoverage:1"),
        BuildLineFactsStep.Tests.File("Pkg", "IThing.cs")
      );

      var marker = nodes.Single(n => n.Label == "Marker.cs");
      Assert.That(
        (marker.State, marker.ExcludedBy, marker.Size, marker.TotalLines),
        Is.EqualTo(("excluded-by-attribute", "ExcludeFromCodeCoverage:1", 0, 0))
      );
      Assert.That(
        nodes.Single(n => n.Label == "IThing.cs").State,
        Is.EqualTo("no-coverable-lines")
      );
      Assert.That(nodes.Single(n => n.Level == "Project").Size, Is.EqualTo(1));
    }

    /// <summary>A library no report measured gets unmeasured file tiles sized by source lines, and no counts.</summary>
    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void UnmeasuredLibrary_IsSizedBySourceLines_WithNoCounts()
    {
      var library = Library([]);
      var nodes = Invoke(
          BuildProvenanceIcicleStep.Create(),
          (
            Array.Empty<LineFact>(),
            new[] { library },
            new[]
            {
              BuildLineFactsStep.Tests.File("Pkg", "A.cs", 40),
              BuildLineFactsStep.Tests.File("Pkg", "Sub/B.cs", 30),
            }
          )
        )
        .ToList();

      var project = nodes.Single(n => n.Level == "Project");
      Assert.That(
        (project.State, project.Size, project.TotalLines),
        Is.EqualTo(("unmeasured", 70, 0))
      );
      Assert.That(nodes.Where(n => n.Level == "File").All(n => n.State == "unmeasured"));
      Assert.That(nodes.Any(n => n.Level == "Method"), Is.False);
    }

    /// <summary>A compiler-generated body whose overload the report doesn't identify says so.</summary>
    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void OrdinalBody_IsLabelledUnresolved()
    {
      var fact = Fact("A.cs", 1, "Pkg.Tests") with { OwnerSignature = "#7" };
      var method = Build([fact]).Single(n => n.Level == "Method");

      Assert.That(method.Label, Is.EqualTo("A.M [overload unresolved, ordinal 7]"));
    }

    /// <summary>No-code libraries have no icicle.</summary>
    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void NoCodeLibrary_HasNoNodes()
    {
      var umbrella = Library([], name: "Umbrella", unit: false, state: "no-code");
      var nodes = Invoke(
        BuildProvenanceIcicleStep.Create(),
        (Array.Empty<LineFact>(), new[] { umbrella }, Array.Empty<SrcInventoryEntry>())
      );

      Assert.That(nodes, Is.Empty);
    }
  }
#endif
}
