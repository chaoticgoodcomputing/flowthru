# Flowthru: We'll Never Fail Again

[![codecov](https://codecov.io/gh/chaoticgoodcomputing/flowthru/branch/main/graph/badge.svg)](https://codecov.io/gh/chaoticgoodcomputing/flowthru)

Flowthru is a data pipeline framework for .NET that promises a stable, fault-free data science and engineering process. The premise is simple:

**A good pipeline will always finish. A broken pipeline will break fast.**

## Agent skills

Flowthru ships an [Agent Skill](https://agentskills.io) so your coding agent knows how to author Flows, Catalogs, schemas, and steps. Install it with the [`skills` CLI](https://skills.sh) — it works with Claude Code, Cursor, Codex, and [many more](https://skills.sh):

```bash
# The umbrella skill — the model, the project structure, and an index of every extension
npx skills add chaoticgoodcomputing/flowthru --skill flowthru
```

The umbrella carries an index of Flowthru's extensions and the command to pull a **deep skill** for each. Add the ones matching your stack:

```bash
# e.g. a project using Python, Parquet, and EF Core
npx skills add chaoticgoodcomputing/flowthru \
  --skill flowthru flowthru-python flowthru-parquet flowthru-efcore
```

The skills live in this repo and ship inside every tagged release, so they carry the **same version code** as the published packages. Pin them to a release the same way you'd pin a package:

```bash
npx skills add chaoticgoodcomputing/flowthru@v0.28.1 --skill flowthru
```

New projects created from a Flowthru `dotnet new` template already bundle the umbrella skill under `.agents/skills/flowthru/`, the directory coding agents share. Claude Code looks for project skills in `.claude/skills/`, so link it there:

```bash
mkdir -p .claude/skills && ln -s ../../.agents/skills/flowthru .claude/skills/flowthru
```

## Roadmap

These are the features Flowthru needs before it is a credible default for .NET ETL projects. They are listed in the order they are planned.

1. **Database Items without a `DbContext`.** Read and write a table from a connection string and a Schema type, with no EF Core model required.
2. **SQL Server as a tested target.** Bulk saves already recognize SQL Server, but only PostgreSQL and SQLite are exercised by tests and examples. SQL Server joins them in the test suite and gets its own example.
3. **Incremental loads.** A Catalog Item that remembers what it has already read (files seen, or the highest key), so a recurring run processes only new data.
4. **Azure Blob Storage.** A storage extension alongside S3.
5. **Scheduling and operations guides.** How to run a Flow from Quartz.NET, Hangfire, and cron, with documented exit codes and retry behavior. Flowthru does not schedule itself.
6. **Documentation and a getting-started path.** A complete README, published packages, and a tutorial from `dotnet new` to a running Flow.

<!-- TODO -->
