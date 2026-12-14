/**
 * Local nx plugin: every .NET project's `build` and `build:release` target is a
 * no-op that depends on one root target, which builds the whole solution in a
 * single `dotnet build Flowthru.slnx` (see project.json `build-solution` and
 * `build-solution:release`).
 *
 * Why: `@nx/dotnet` infers one `dotnet build --no-dependencies` per project. Each
 * of those starts its own MSBuild and re-evaluates the shared graph, so a Core
 * edit took about 40 s to build the library test projects, against 11-20 s
 * through one solution build. MSBuild's own incremental build (about 8 s when
 * nothing changed) replaces nx's per-project cache, so the root target is never
 * cached and can't hand back stale binaries.
 *
 * nx merges this plugin's targets over the ones `@nx/dotnet` infers for the same
 * project root (it must come after `@nx/dotnet` in nx.json). The executor
 * differs, so the inferred command, args and outputs are dropped rather than
 * merged. Projects outside Flowthru.slnx also get the no-op: the solution build
 * doesn't build them, as `flowthru:restore` doesn't restore them.
 */

const { dirname } = require('node:path');

const solutionBuild = (rootTarget, configuration) => ({
  executor: 'nx:noop',
  dependsOn: [`flowthru:${rootTarget}`],
  cache: false,
  inputs: [],
  outputs: [],
  metadata: {
    description: `Builds the whole solution (${configuration}) through flowthru:${rootTarget}`,
    technologies: ['dotnet'],
  },
});

const targets = {
  build: solutionBuild('build-solution', 'Debug'),
  'build:release': solutionBuild('build-solution:release', 'Release'),
};

module.exports = {
  name: 'flowthru/dotnet-solution-build',
  createNodesV2: [
    '**/*.{csproj,fsproj,vbproj}',
    (projectFiles) =>
      projectFiles.map((file) => [file, { projects: { [dirname(file)]: { targets } } }]),
  ],
};
