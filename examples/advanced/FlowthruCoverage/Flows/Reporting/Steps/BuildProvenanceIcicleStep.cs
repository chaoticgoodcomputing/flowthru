using Flowthru.Step;
using FlowthruCoverage.Data._01_Raw.Schemas;
using FlowthruCoverage.Data._02_Intermediate.Schemas;
using FlowthruCoverage.Data._04_Reporting.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
#endif

namespace FlowthruCoverage.Flows.Reporting.Steps;

/// <summary>
/// Builds the per-library icicle hierarchy (Project → Directory → File →
/// Method) with line-level provenance tracking. Each node carries four
/// counts — total / any-covered / unit-covered / integration-covered —
/// from which the downstream renderer composes an RGB colour encoding.
/// </summary>
/// <remarks>
/// <para>
/// Each line belongs to the library that owns its file (the source
/// inventory's owner), whichever assembly coverlet found it in, so a file
/// compiled into several assemblies (linked sources) counts once. Its
/// provenance comes from the entries that hit it: a <b>unit</b> hit is one
/// from a test project whose declared target (from the run manifest) is that
/// library; an <b>integration</b> hit is one from an example entry. Every
/// other hit (peer test projects, dedicated integration suites) counts toward
/// "any covered" only.
/// </para>
/// <para>
/// Structural machinery: path canonicalisation, directory chain walk,
/// bottom-up roll-up. Each node carries the four counts the downstream
/// renderer uses to derive the per-tile RGB encoding.
/// </para>
/// <para>
/// <strong>Inventory fallback:</strong> a Library project listed in the
/// manifest but absent from the coverage stream (i.e. its test project
/// produced no Cobertura data because it has no tests to run) is
/// synthesised from <see cref="SrcInventoryEntry"/> rows as a 0%-coverage
/// Project/Directory/File subtree. This keeps such projects visible in
/// the report — they appear at the top of cold spots — rather than being
/// silently dropped.
/// </para>
/// </remarks>
[FlowthruStep]
public static class BuildProvenanceIcicleStep
{
  public static Func<
    (
      IEnumerable<MethodLineRow>,
      IEnumerable<ProjectManifestEntry>,
      IEnumerable<SrcInventoryEntry>
    ),
    IEnumerable<ProvenanceIcicleNode>
  > Create()
  {
    return inputs =>
    {
      var (rows, manifestEntries, inventory) = inputs;

      var inventoryList = inventory.ToList();
      var libraryPackages = manifestEntries
        .Where(e => e.ProjectType == "Library")
        .Select(e => e.AssemblyName)
        .ToHashSet(StringComparer.Ordinal);
      var relativePaths = inventoryList.ToDictionary(
        e => e.RepoPath,
        e => e.RelativePath,
        StringComparer.Ordinal
      );

      var canonical = rows.Where(r => libraryPackages.Contains(r.FileOwner))
        .Select(r => (Row: r, Relative: relativePaths.GetValueOrDefault(r.RepoPath)))
        .Where(t => t.Relative is not null)
        .ToList();

      var methodNodes = canonical
        .GroupBy(t =>
          (
            Library: t.Row.FileOwner,
            Relative: t.Relative!,
            t.Row.OwnerClass,
            t.Row.OwnerMethod,
            t.Row.OwnerSignature
          )
        )
        .Select(g =>
        {
          var srcPackage = g.Key.Library;

          // For each distinct line, derive a 3-bit provenance:
          // (anyCovered, unitCovered, integrationCovered). Lines with zero
          // hits across all rows count toward the denominator only.
          var lineProvenance = g.GroupBy(t => t.Row.LineNumber)
            .Select(lg =>
            {
              var hits = lg.Where(t => t.Row.Hits > 0).ToList();
              return new
              {
                Any = hits.Count > 0,
                Unit = hits.Any(t =>
                  string.Equals(t.Row.TargetAssembly, srcPackage, StringComparison.Ordinal)
                ),
                Integration = hits.Any(t => t.Row.EntryKind == "example"),
              };
            })
            .ToList();

          var totalLines = lineProvenance.Count;
          var anyCovered = lineProvenance.Count(l => l.Any);
          var unitCovered = lineProvenance.Count(l => l.Unit);
          var integrationCovered = lineProvenance.Count(l => l.Integration);

          var fileId = MakeFileId(srcPackage, g.Key.Relative);
          var methodId = $"{fileId}::{g.Key.OwnerClass}.{g.Key.OwnerMethod}{g.Key.OwnerSignature}";
          var label = ShortClassName(g.Key.OwnerClass) is { Length: > 0 } shortClass
            ? $"{shortClass}.{g.Key.OwnerMethod}{g.Key.OwnerSignature}"
            : $"{g.Key.OwnerMethod}{g.Key.OwnerSignature}";

          return new ProvenanceIcicleNode
          {
            Id = methodId,
            ParentId = fileId,
            Label = label,
            Level = "Method",
            TotalLines = totalLines,
            AnyCovered = anyCovered,
            UnitCovered = unitCovered,
            IntegrationCovered = integrationCovered,
          };
        })
        .Where(n => n.TotalLines > 0)
        .ToList();

      var fileNodes = methodNodes
        .GroupBy(m => m.ParentId)
        .Select(g =>
        {
          var (srcPackage, relative) = SplitFileId(g.Key);
          var (parentId, fileLabel) = ResolveFileParent(srcPackage, relative);
          return new ProvenanceIcicleNode
          {
            Id = g.Key,
            ParentId = parentId,
            Label = fileLabel,
            Level = "File",
            TotalLines = g.Sum(m => m.TotalLines),
            AnyCovered = g.Sum(m => m.AnyCovered),
            UnitCovered = g.Sum(m => m.UnitCovered),
            IntegrationCovered = g.Sum(m => m.IntegrationCovered),
          };
        })
        .ToList();

      var directoryParents = new Dictionary<string, string>(StringComparer.Ordinal);
      var directoryLabels = new Dictionary<string, string>(StringComparer.Ordinal);
      foreach (var file in fileNodes)
        RecordDirectoryChain(file.ParentId, directoryParents, directoryLabels);

      var filesByParent = fileNodes
        .GroupBy(f => f.ParentId, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

      var subdirsByParent = directoryParents
        .GroupBy(kv => kv.Value, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).ToList(), StringComparer.Ordinal);

      var dirAggregates = new Dictionary<string, NodeCounts>(StringComparer.Ordinal);
      foreach (var dirId in directoryParents.Keys.OrderByDescending(id => id.Count(c => c == '/')))
      {
        var acc = new NodeCounts();
        if (filesByParent.TryGetValue(dirId, out var fs))
        {
          foreach (var f in fs)
            acc = acc.Add(f);
        }
        if (subdirsByParent.TryGetValue(dirId, out var ss))
        {
          foreach (var subId in ss)
            acc = acc.Add(dirAggregates[subId]);
        }
        dirAggregates[dirId] = acc;
      }

      var directoryNodes = directoryParents
        .Select(kv =>
        {
          var counts = dirAggregates[kv.Key];
          return new ProvenanceIcicleNode
          {
            Id = kv.Key,
            ParentId = kv.Value,
            Label = directoryLabels[kv.Key],
            Level = "Directory",
            TotalLines = counts.Total,
            AnyCovered = counts.Any,
            UnitCovered = counts.Unit,
            IntegrationCovered = counts.Integration,
          };
        })
        .ToList();

      var projectIds = fileNodes
        .Select(f => f.ParentId)
        .Concat(directoryNodes.Select(d => d.ParentId))
        .Where(p => !p.Contains("::", StringComparison.Ordinal))
        .ToHashSet(StringComparer.Ordinal);

      var projectNodes = projectIds
        .Select(projectId =>
        {
          var topFiles = filesByParent.TryGetValue(projectId, out var fs)
            ? fs
            : new List<ProvenanceIcicleNode>();
          var topDirs = subdirsByParent.TryGetValue(projectId, out var ds)
            ? ds
            : new List<string>();

          var acc = new NodeCounts();
          foreach (var f in topFiles)
            acc = acc.Add(f);
          foreach (var d in topDirs)
            acc = acc.Add(dirAggregates[d]);

          return new ProvenanceIcicleNode
          {
            Id = projectId,
            ParentId = string.Empty,
            Label = projectId,
            Level = "Project",
            TotalLines = acc.Total,
            AnyCovered = acc.Any,
            UnitCovered = acc.Unit,
            IntegrationCovered = acc.Integration,
          };
        })
        .ToList();

      // Synthesise 0%-coverage nodes for Library projects in the manifest
      // that produced no coverage rows. Without this fallback they're
      // invisible — hollow test projects emit no Cobertura output, so a
      // src package with real code but no tests would silently disappear
      // from the report.
      var coveredProjects = projectNodes.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
      var missingProjects = libraryPackages
        .Where(p => !coveredProjects.Contains(p))
        .ToHashSet(StringComparer.Ordinal);

      var synthetic = SynthesiseFromInventory(missingProjects, inventoryList);

      return projectNodes
        .Concat(synthetic.Projects)
        .OrderBy(p => p.Id, StringComparer.Ordinal)
        .Concat(
          directoryNodes.Concat(synthetic.Directories).OrderBy(d => d.Id, StringComparer.Ordinal)
        )
        .Concat(fileNodes.Concat(synthetic.Files).OrderBy(f => f.Id, StringComparer.Ordinal))
        .Concat(methodNodes.OrderBy(m => m.Id, StringComparer.Ordinal));
    };
  }

  // ── Inventory fallback ─────────────────────────────────────────────

  private record SyntheticNodes(
    List<ProvenanceIcicleNode> Projects,
    List<ProvenanceIcicleNode> Directories,
    List<ProvenanceIcicleNode> Files
  );

  /// <summary>
  /// Build 0%-coverage Project/Directory/File nodes for src packages that
  /// have inventory entries but no coverage data. Method-level nodes are
  /// omitted — inventory has no method awareness — so these projects show
  /// up in the scoreboard and drill-down but contribute zero rows to the
  /// per-method checklist (they appear there only once real tests start
  /// producing coverage rows).
  /// </summary>
  private static SyntheticNodes SynthesiseFromInventory(
    HashSet<string> missingProjects,
    List<SrcInventoryEntry> inventory
  )
  {
    var projects = new List<ProvenanceIcicleNode>();
    var directories = new List<ProvenanceIcicleNode>();
    var files = new List<ProvenanceIcicleNode>();

    var byProject = inventory
      .Where(e => missingProjects.Contains(e.AssemblyName))
      .GroupBy(e => e.AssemblyName, StringComparer.Ordinal);

    foreach (var pkg in byProject)
    {
      var srcPackage = pkg.Key;
      var directoryParents = new Dictionary<string, string>(StringComparer.Ordinal);
      var directoryLabels = new Dictionary<string, string>(StringComparer.Ordinal);

      foreach (var entry in pkg)
      {
        var normalised = entry.RelativePath.Replace('\\', '/');
        var fileId = MakeFileId(srcPackage, normalised);
        var (parentId, fileLabel) = ResolveFileParent(srcPackage, normalised);

        files.Add(
          new ProvenanceIcicleNode
          {
            Id = fileId,
            ParentId = parentId,
            Label = fileLabel,
            Level = "File",
            TotalLines = entry.TotalLines,
            AnyCovered = 0,
            UnitCovered = 0,
            IntegrationCovered = 0,
          }
        );

        RecordDirectoryChain(parentId, directoryParents, directoryLabels);
      }

      // Aggregate file totals up into directory nodes, then a project node.
      var filesUnderDir = files
        .Where(f => f.Id.StartsWith(srcPackage + "::", StringComparison.Ordinal))
        .GroupBy(f => f.ParentId, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

      var subdirsByParent = directoryParents
        .GroupBy(kv => kv.Value, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).ToList(), StringComparer.Ordinal);

      var dirTotals = new Dictionary<string, int>(StringComparer.Ordinal);
      foreach (var dirId in directoryParents.Keys.OrderByDescending(id => id.Count(c => c == '/')))
      {
        var sum = 0;
        if (filesUnderDir.TryGetValue(dirId, out var fs))
          sum += fs.Sum(f => f.TotalLines);
        if (subdirsByParent.TryGetValue(dirId, out var ss))
          sum += ss.Sum(sub => dirTotals[sub]);
        dirTotals[dirId] = sum;
      }

      foreach (var (dirId, parentId) in directoryParents)
      {
        directories.Add(
          new ProvenanceIcicleNode
          {
            Id = dirId,
            ParentId = parentId,
            Label = directoryLabels[dirId],
            Level = "Directory",
            TotalLines = dirTotals[dirId],
            AnyCovered = 0,
            UnitCovered = 0,
            IntegrationCovered = 0,
          }
        );
      }

      var projectTotal = 0;
      if (filesUnderDir.TryGetValue(srcPackage, out var topFiles))
        projectTotal += topFiles.Sum(f => f.TotalLines);
      if (subdirsByParent.TryGetValue(srcPackage, out var topDirs))
        projectTotal += topDirs.Sum(sub => dirTotals[sub]);

      projects.Add(
        new ProvenanceIcicleNode
        {
          Id = srcPackage,
          ParentId = string.Empty,
          Label = srcPackage,
          Level = "Project",
          TotalLines = projectTotal,
          AnyCovered = 0,
          UnitCovered = 0,
          IntegrationCovered = 0,
        }
      );
    }

    return new SyntheticNodes(projects, directories, files);
  }

  /// <summary>
  /// Aggregator-friendly four-tuple of line counts, used during the
  /// bottom-up directory roll-up. Records the same four numbers
  /// surfaced on the output <see cref="ProvenanceIcicleNode"/>.
  /// </summary>
  private readonly record struct NodeCounts(int Total, int Any, int Unit, int Integration)
  {
    public NodeCounts Add(ProvenanceIcicleNode n) =>
      new(
        Total + n.TotalLines,
        Any + n.AnyCovered,
        Unit + n.UnitCovered,
        Integration + n.IntegrationCovered
      );

    public NodeCounts Add(NodeCounts other) =>
      new(Total + other.Total, Any + other.Any, Unit + other.Unit, Integration + other.Integration);
  }

  // ── Path / id helpers ──────────────────────────────────────────────

  private static (string ParentId, string Label) ResolveFileParent(
    string srcPackage,
    string relativePath
  )
  {
    var lastSlash = relativePath.LastIndexOf('/');
    if (lastSlash < 0)
      return (srcPackage, relativePath);
    var dirPath = relativePath[..lastSlash];
    var fileName = relativePath[(lastSlash + 1)..];
    return ($"{srcPackage}::{dirPath}/", fileName);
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
      if (idx < 0)
        return;
      if (directoryParents.ContainsKey(current))
        return;

      var srcPackage = current[..idx];
      var dirPath = current[(idx + 2)..].TrimEnd('/');
      var lastSlash = dirPath.LastIndexOf('/');

      string parent;
      string label;
      if (lastSlash < 0)
      {
        parent = srcPackage;
        label = dirPath;
      }
      else
      {
        parent = $"{srcPackage}::{dirPath[..lastSlash]}/";
        label = dirPath[(lastSlash + 1)..];
      }

      directoryParents[current] = parent;
      directoryLabels[current] = label;
      current = parent;
    }
  }

  private static string MakeFileId(string srcPackage, string sourceFile) =>
    $"{srcPackage}::{sourceFile}";

  private static (string SrcPackage, string SourceFile) SplitFileId(string fileId)
  {
    var idx = fileId.IndexOf("::", StringComparison.Ordinal);
    return idx < 0 ? (string.Empty, fileId) : (fileId[..idx], fileId[(idx + 2)..]);
  }

  private static string ShortClassName(string fullyQualified)
  {
    if (string.IsNullOrEmpty(fullyQualified))
      return string.Empty;
    var lastDot = fullyQualified.LastIndexOf('.');
    return lastDot >= 0 ? fullyQualified[(lastDot + 1)..] : fullyQualified;
  }

#if FUNIT_ENABLED
  /// <summary>FUnit tests for <see cref="BuildProvenanceIcicleStep"/>.</summary>
  public class Tests : FUnitContext
  {
    private static ProjectManifestEntry Manifest(string assemblyName, string projectType) =>
      new()
      {
        AssemblyName = assemblyName,
        ProjectType = projectType,
        Subgroup = "Core",
        Csproj = $"src/{assemblyName}/{assemblyName}.csproj",
        ProjectDir = $"src/{assemblyName}/",
        InSolution = true,
        HasCode = true,
      };

    private static SrcInventoryEntry Inventory(string owner, string relativePath, int totalLines) =>
      new()
      {
        AssemblyName = owner,
        RelativePath = relativePath,
        TotalLines = totalLines,
        RepoPath = $"src/{owner}/{relativePath}",
        ExcludedByFile = "",
      };

    /// <summary>
    /// A line of <paramref name="srcPackage"/>'s file at <paramref name="sourceFile"/>
    /// (<c>/repo/src/Pkg/A.cs</c>), hit by <paramref name="testProject"/>. A test
    /// project <c>X.Tests</c> declares target <c>X</c>; a name starting with
    /// <c>Ex</c> is an example.
    /// </summary>
    private static MethodLineRow Row(
      string srcPackage,
      string sourceFile,
      string className,
      string methodName,
      string methodSignature,
      int lineNumber,
      int hits,
      string testProject
    ) =>
      new()
      {
        RunId = "lib",
        CommitSha = "c",
        TestProject = testProject,
        EntryKind = testProject.StartsWith("Ex", StringComparison.Ordinal) ? "example" : "project",
        TargetAssembly = testProject.EndsWith(".Tests", StringComparison.Ordinal) ? testProject[..^6] : "",
        SrcPackage = srcPackage,
        IsTargetPackage = testProject == srcPackage + ".Tests",
        FileOwner = srcPackage,
        RepoPath = sourceFile.Replace("/repo/", ""),
        OwnerClass = className,
        OwnerMethod = methodName,
        OwnerSignature = methodSignature,
        IsCompilerGenerated = false,
        FoldedFromClass = className,
        FoldedFromMethod = methodName,
        LineNumber = lineNumber,
        Hits = hits,
        BranchesCovered = 0,
        BranchesValid = 0,
      };

    /// <summary>Runs the step with an inventory that lists every file the rows name.</summary>
    private List<ProvenanceIcicleNode> Build(
      MethodLineRow[] rows,
      ProjectManifestEntry[] manifest
    ) =>
      Invoke(
          BuildProvenanceIcicleStep.Create(),
          (
            rows,
            manifest,
            rows.Select(r => r.RepoPath)
              .Distinct()
              .Select(path =>
              {
                var owner = path.Split('/')[1];
                return Inventory(owner, path[$"src/{owner}/".Length..], 100);
              })
              .ToArray()
          )
        )
        .ToList();

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void RobustlyCovered_ByUnitAndIntegration_BothCountsIncrement()
    {
      // Line 1 hit by both the unit test (Pkg.Tests) and an integration source (ExA).
      var rows = new[]
      {
        Row("Pkg", "/repo/src/Pkg/A.cs", "Pkg.A", "M", "()", 1, 1, "Pkg.Tests"),
        Row("Pkg", "/repo/src/Pkg/A.cs", "Pkg.A", "M", "()", 1, 1, "ExA"),
      };
      var manifest = new[]
      {
        Manifest("Pkg", "Library"),
        Manifest("Pkg.Tests", "LibraryTest"),
        Manifest("ExA", "Example"),
      };

      var method = Build(rows, manifest).Single(n => n.Level == "Method");

      Assert.That(method.TotalLines, Is.EqualTo(1));
      Assert.That(method.AnyCovered, Is.EqualTo(1));
      Assert.That(method.UnitCovered, Is.EqualTo(1));
      Assert.That(method.IntegrationCovered, Is.EqualTo(1));
    }

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void UnitOnly_LineCountsAsUnitButNotIntegration()
    {
      var rows = new[] { Row("Pkg", "/repo/src/Pkg/A.cs", "Pkg.A", "M", "()", 1, 1, "Pkg.Tests") };
      var manifest = new[] { Manifest("Pkg", "Library"), Manifest("Pkg.Tests", "LibraryTest") };

      var method = Build(rows, manifest).Single(n => n.Level == "Method");

      Assert.That(method.AnyCovered, Is.EqualTo(1));
      Assert.That(method.UnitCovered, Is.EqualTo(1));
      Assert.That(method.IntegrationCovered, Is.EqualTo(0));
    }

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void IntegrationOnly_LineCountsAsIntegrationButNotUnit()
    {
      var rows = new[] { Row("Pkg", "/repo/src/Pkg/A.cs", "Pkg.A", "M", "()", 1, 1, "ExA") };
      var manifest = new[] { Manifest("Pkg", "Library"), Manifest("ExA", "Example") };

      var method = Build(rows, manifest).Single(n => n.Level == "Method");

      Assert.That(method.AnyCovered, Is.EqualTo(1));
      Assert.That(method.UnitCovered, Is.EqualTo(0));
      Assert.That(method.IntegrationCovered, Is.EqualTo(1));
    }

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void PeerOnly_AnyCovered_ButNeitherUnitNorIntegration()
    {
      // Hit only by a peer test project, whose declared target is OtherPkg.
      var rows = new[]
      {
        Row("Pkg", "/repo/src/Pkg/A.cs", "Pkg.A", "M", "()", 1, 1, "OtherPkg.Tests"),
      };
      var manifest = new[]
      {
        Manifest("Pkg", "Library"),
        Manifest("OtherPkg.Tests", "LibraryTest"),
      };

      var method = Build(rows, manifest).Single(n => n.Level == "Method");

      Assert.That(method.AnyCovered, Is.EqualTo(1));
      Assert.That(method.UnitCovered, Is.EqualTo(0));
      Assert.That(method.IntegrationCovered, Is.EqualTo(0));
    }

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void Uncovered_AllCountsZero_ExceptTotal()
    {
      var rows = new[] { Row("Pkg", "/repo/src/Pkg/A.cs", "Pkg.A", "M", "()", 1, 0, "Pkg.Tests") };
      var manifest = new[] { Manifest("Pkg", "Library"), Manifest("Pkg.Tests", "LibraryTest") };

      var method = Build(rows, manifest).Single(n => n.Level == "Method");

      Assert.That(method.TotalLines, Is.EqualTo(1));
      Assert.That(method.AnyCovered, Is.EqualTo(0));
      Assert.That(method.UnitCovered, Is.EqualTo(0));
      Assert.That(method.IntegrationCovered, Is.EqualTo(0));
    }

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void DirectoryRollup_SumsCountsAcrossDescendants()
    {
      var rows = new[]
      {
        // Sub/Top.cs: 1 unit-only line + 1 uncovered line
        Row("Pkg", "/repo/src/Pkg/Sub/Top.cs", "Pkg.Sub.Top", "M", "()", 1, 1, "Pkg.Tests"),
        Row("Pkg", "/repo/src/Pkg/Sub/Top.cs", "Pkg.Sub.Top", "M", "()", 2, 0, "Pkg.Tests"),
        // Sub/Inner/Deep.cs: 1 integration-only line
        Row("Pkg", "/repo/src/Pkg/Sub/Inner/Deep.cs", "Pkg.Sub.Inner.Deep", "M", "()", 1, 1, "ExA"),
      };
      var manifest = new[]
      {
        Manifest("Pkg", "Library"),
        Manifest("Pkg.Tests", "LibraryTest"),
        Manifest("ExA", "Example"),
      };

      var sub = Build(rows, manifest).Single(n => n.Level == "Directory" && n.Label == "Sub");

      Assert.That(sub.TotalLines, Is.EqualTo(3));
      Assert.That(sub.AnyCovered, Is.EqualTo(2));
      Assert.That(sub.UnitCovered, Is.EqualTo(1));
      Assert.That(sub.IntegrationCovered, Is.EqualTo(1));
    }

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void ParentIds_FormValidTree()
    {
      var rows = new[]
      {
        Row("Pkg", "/repo/src/Pkg/A.cs", "Pkg.A", "M", "()", 1, 1, "Pkg.Tests"),
        Row("Pkg", "/repo/src/Pkg/Sub/Inner/B.cs", "Pkg.Sub.Inner.B", "M", "()", 1, 1, "Pkg.Tests"),
      };
      var manifest = new[] { Manifest("Pkg", "Library"), Manifest("Pkg.Tests", "LibraryTest") };

      var nodes = Build(rows, manifest).ToList();
      var ids = nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);

      foreach (var node in nodes)
      {
        if (node.Level == "Project")
          Assert.That(node.ParentId, Is.EqualTo(string.Empty));
        else
          Assert.That(ids, Does.Contain(node.ParentId));
      }
    }

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void LinkedSource_CountsOnce_UnderItsOwner()
    {
      // Pkg's A.cs is also compiled into Peer: the same line arrives from both assemblies.
      var linked = Row("Pkg", "/repo/src/Pkg/A.cs", "Pkg.A", "M", "()", 1, 1, "Pkg.Tests") with
      {
        SrcPackage = "Peer",
      };
      var rows = new[] { Row("Pkg", "/repo/src/Pkg/A.cs", "Pkg.A", "M", "()", 1, 0, "Pkg.Tests"), linked };
      var manifest = new[] { Manifest("Pkg", "Library"), Manifest("Peer", "Library") };

      var nodes = Build(rows, manifest);

      var method = nodes.Single(n => n.Level == "Method");
      Assert.That((method.TotalLines, method.UnitCovered), Is.EqualTo((1, 1)));
      Assert.That(nodes.Where(n => n.Level == "Project").Select(n => n.Id), Is.EqualTo(new[] { "Pkg" }));
    }

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void InventoryFallback_SynthesisesZeroCoverageNodes_ForProjectMissingFromCoverage()
    {
      // No coverage rows at all — but the manifest declares the project and
      // the inventory lists two of its source files. The step should emit a
      // Project + Directory + File subtree marked 0% across the board.
      var manifest = new[]
      {
        Manifest("EmptyPkg", "Library"),
      };
      var inventory = new[]
      {
        Inventory("EmptyPkg", "A.cs", 40),
        Inventory("EmptyPkg", "Sub/B.cs", 30),
      };

      var nodes = Invoke(
          BuildProvenanceIcicleStep.Create(),
          (Array.Empty<MethodLineRow>(), manifest, inventory)
        )
        .ToList();

      var project = nodes.Single(n => n.Level == "Project");
      Assert.That(project.Id, Is.EqualTo("EmptyPkg"));
      Assert.That(project.TotalLines, Is.EqualTo(70)); // 40 + 30
      Assert.That(project.AnyCovered, Is.EqualTo(0));
      Assert.That(project.UnitCovered, Is.EqualTo(0));
      Assert.That(project.IntegrationCovered, Is.EqualTo(0));

      Assert.That(nodes.Count(n => n.Level == "File"), Is.EqualTo(2));
      Assert.That(nodes.Count(n => n.Level == "Directory"), Is.EqualTo(1));
      Assert.That(nodes.Count(n => n.Level == "Method"), Is.EqualTo(0));
    }

    [FUnitStepTest(typeof(BuildProvenanceIcicleStep))]
    public void InventoryFallback_DoesNotShadowCoveredProject()
    {
      // The project HAS coverage data; the inventory row for the same project
      // should be ignored (we don't want to overwrite real coverage with
      // a synthetic 0% row).
      var rows = new[] { Row("Pkg", "/repo/src/Pkg/A.cs", "Pkg.A", "M", "()", 1, 1, "Pkg.Tests") };
      var manifest = new[] { Manifest("Pkg", "Library"), Manifest("Pkg.Tests", "LibraryTest") };
      var inventory = new[]
      {
        Inventory("Pkg", "A.cs", 999),
      };

      var project = Invoke(BuildProvenanceIcicleStep.Create(), (rows, manifest, inventory))
        .Single(n => n.Level == "Project" && n.Id == "Pkg");

      // Should use coverlet's TotalLines (1), not inventory's (999).
      Assert.That(project.TotalLines, Is.EqualTo(1));
      Assert.That(project.UnitCovered, Is.EqualTo(1));
    }
  }
#endif
}
