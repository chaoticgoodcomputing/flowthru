# 1.0.0 (2026-12-17)

### 🚀 Features

- ⚠️  **catalog:** items bind per environment, declare checks, and test them with FUnit ([#171](https://github.com/chaoticgoodcomputing/flowthru/pull/171))
- **catalog:** an item's write semantics can't vary by environment ([27974237](https://github.com/chaoticgoodcomputing/flowthru/commit/27974237))
- **coverage:** snapshot working trees and pick each entry's newest pass ([c91ad1ce](https://github.com/chaoticgoodcomputing/flowthru/commit/c91ad1ce))
- **coverage:** stack coverage runs into one report, judged per file ([e859dcee](https://github.com/chaoticgoodcomputing/flowthru/commit/e859dcee))
- **coverage:** order the heatmap's libraries by their dependency count ([8497d405](https://github.com/chaoticgoodcomputing/flowthru/commit/8497d405))
- **coverage:** read the heatmap's libraries top to bottom ([0f4f275c](https://github.com/chaoticgoodcomputing/flowthru/commit/0f4f275c))
- **coverage:** order the heatmap's libraries by their dependents ([0ffdac9b](https://github.com/chaoticgoodcomputing/flowthru/commit/0ffdac9b))
- ⚠️  **efcore:** bulk saves on linq2db; retire Flowthru.Extensions.EFCore.Bulk ([12629399](https://github.com/chaoticgoodcomputing/flowthru/commit/12629399))
- ⚠️  **extensions:** remove the Google Sheets extension ([e2408636](https://github.com/chaoticgoodcomputing/flowthru/commit/e2408636))
- **hooks:** run the affected tests when an agent stops ([9bb2ebf3](https://github.com/chaoticgoodcomputing/flowthru/commit/9bb2ebf3))
- **hooks:** test what changed since the last stop, and record its coverage ([00a384b0](https://github.com/chaoticgoodcomputing/flowthru/commit/00a384b0))

### 🩹 Fixes

- run the link interceptor on synthesized reference pages ([#170](https://github.com/chaoticgoodcomputing/flowthru/pull/170), [#162](https://github.com/chaoticgoodcomputing/flowthru/issues/162))
- **build:** examples under src/ don't get the libraries' build settings ([6e335297](https://github.com/chaoticgoodcomputing/flowthru/commit/6e335297))
- **coverage:** collect coverage from one runner with a run manifest ([807858f9](https://github.com/chaoticgoodcomputing/flowthru/commit/807858f9))
- **coverage:** stage one declared run and refuse inputs that break the contract ([c249a2f0](https://github.com/chaoticgoodcomputing/flowthru/commit/c249a2f0))
- **coverage:** count every report figure from one line-level fact table ([9bd255bb](https://github.com/chaoticgoodcomputing/flowthru/commit/9bd255bb))
- **coverage:** check duplicate test targets in the catalog; tighten staleness ([e1f1ede2](https://github.com/chaoticgoodcomputing/flowthru/commit/e1f1ede2))
- **coverage:** the runner closes a crashed run and refuses a filter beside examples ([f54cd97a](https://github.com/chaoticgoodcomputing/flowthru/commit/f54cd97a))
- **coverage:** an async overload keeps its own method row ([23b0cdc8](https://github.com/chaoticgoodcomputing/flowthru/commit/23b0cdc8))
- **duckdb:** refuse in-place endpoints that aren't Parquet ([11d6b7f4](https://github.com/chaoticgoodcomputing/flowthru/commit/11d6b7f4))
- **efcore:** an Npgsql table has no opinion on an item's bulk save ([2f9981fc](https://github.com/chaoticgoodcomputing/flowthru/commit/2f9981fc))
- **templates:** a project made from Flowthru.Iris runs under any name ([50e6edf4](https://github.com/chaoticgoodcomputing/flowthru/commit/50e6edf4))
- **tests:** compare analyzer diagnostics in source order ([50bdd413](https://github.com/chaoticgoodcomputing/flowthru/commit/50bdd413))
- **tests:** the example harness cache keys on the requested examples ([31e7cc7c](https://github.com/chaoticgoodcomputing/flowthru/commit/31e7cc7c))

### 🔥 Performance

- **core:** release in-memory intermediates after their last reader ([e85faf2a](https://github.com/chaoticgoodcomputing/flowthru/commit/e85faf2a))

### ⚠️  Breaking Changes

- **efcore:** bulk saves on linq2db; retire Flowthru.Extensions.EFCore.Bulk  ([12629399](https://github.com/chaoticgoodcomputing/flowthru/commit/12629399))
  the Bulk package is gone (see
  docs/guides/upgrading-from-efcore-bulk.md). SQLite no longer upserts in
  bulk, and generated int keys are numbered by the database unless
  BulkSaveOptions.KeepIdentity is set.
- **extensions:** remove the Google Sheets extension  ([e2408636](https://github.com/chaoticgoodcomputing/flowthru/commit/e2408636))
  Flowthru.Extensions.Google.Sheets is no longer built or
  published, and the GoogleSheets dotnet new template is removed. A project
  that reads or writes Google Sheets stays on 0.30, or exports the sheet to
  CSV or Excel and binds that.
- **catalog:** items bind per environment, declare checks, and test them with FUnit  ([#171](https://github.com/chaoticgoodcomputing/flowthru/pull/171))
  CsvItemFactoryExtensions, ExcelItemFactoryExtensions,
  ParquetItemFactoryExtensions, XmlItemFactoryExtensions,
  EFCoreItemFactoryExtensions and GoogleSheetsItemFactoryExtensions are
  deleted. Declare the item with Item.Of<T>(…).Bind(b => …) instead.
  * feat(core)!: retire ItemFactory and items built directly from an adapter
  A catalog declaration is now the only way to build an item. ItemFactory and
  HandBuiltCatalogExtensions.WithChecks are deleted, and the Item<T>
  constructor over an adapter is internal. Every item now has capabilities
  (none unless its declaration opts in), so AsStream() and InPlace() no
  longer infer them from the adapter type: a view needs the opt-in.
  BREAKING CHANGE: ItemFactory (Enumerable, Singleton, Directory, Bind) and
  item.WithChecks(…) are gone, and new Item<T>(label, adapter, …) no longer
  compiles. Declare items in a catalog with Declare(Item.Of<T>(…)…Bind(…));
  bind a hand-built catalog with WithBindingContext(…).
  * docs: retire ItemFactory from guides, skills and ADRs
  The upgrade guide gains a section with the replacement for every
  ItemFactory form, what changes when an item moves into a catalog, and why
  there is no automatic fix. The EF Core guide, FT3013 and the catalog
  developer skill drop their ItemFactory and WithChecks advice, and ADRs
  0008, 0011 and 0012 get dated amendments.
  * feat(efcore): fingerprint an EF Core table from its binding
  EFCoreTableBinding gains WithFingerprintColumn(…) for DateTime and
  DateTime? columns, so a catalog item can join the cache plan without a
  hand-built adapter. The selector is checked when the item is declared, the
  binding reports the column as FingerprintColumn, and the adapter it builds
  still names its single-writer store.
  * test(efcore): fingerprint declared EF Core table items
  Declared items with and without a fingerprint column, the nullable
  overload, a refused selector, the reported value, the single-writer laws
  over the binding's adapter, and FT3025 refusing a fingerprinted output
  beside a staged one.
  * docs: document fingerprinted EF Core tables
  The EF Core guide, README and skill show WithFingerprintColumn(…) on an
  EFCoreTable() binding, the upgrade guide drops the custom-binding
  workaround, and ADR 0032 notes that the direct factories it kept are
  retired.
  * feat(core): a state store keeps a conditionally written lock record
  ISupportsStateLock is what every store holding recorded metadata must
  offer: a small record beside the document, read with a version and
  written only while that version is current, atomically against every
  other writer. Core builds the state lock on it.
  The local file medium keeps it in '<path>.lock', compared and written
  under a brief operating-system lock; the in-memory adapter keeps it in
  the instance. ISupportsStateLockLaws states the contract.
  * feat(core)!: judge item constraints from the declaration, not the adapter
  .Constrain(Func<StorageTraits, StorageTraits>) is removed. An item's
  restrictions are declared values on the anchor (.ReadOnly(), .WriteOnly(),
  .MaxWriters(n), .MaxReaders(n)) and any binding satisfies them, so hermetic
  pre-flight (FT3010) decides them from the declaration without the adapter.
  Requiring persistence is the .Persistent() opt-in, checked by the typed Bind
  against IPersistentMedium on every arm's medium half.
  Bulk-transfer negotiation reads declared evidence only: the streaming rung
  needs .Streamable() on the source and .StreamingSink() on the target.
  BREAKING CHANGE: Constrain, ItemConstraints.Apply/Unsatisfied,
  StorageTraits.WriteCapacity/ReadCapacity are removed;
  ConstraintUnsatisfied.Trait and ConstraintViolated.TraitName are renamed
  Constraint.
  * feat(core)!: runs and flowthru check hold a state lock on recorded metadata
  A check that judged stored data while a step rewrote it could put back
  failures the rewrite cleared, and two saves of one document that
  interleaved lost one of them. Every recorded-metadata document now has a
  state lock, built on its store's lock record:
  - a run that writes holds it shared, from before it reads the marks
    until it has saved them; runs overlap, and each save takes the
    document's writer slot, so concurrent runs lose none of each other's
    saves;
  - flowthru check, migrate --apply, clean --apply and clean adopt hold it
    alone;
  - holders lease it for 30 s and renew it every 10 s; a lapsed entry is
    dropped by the next operation, so a dead process blocks for one lease;
  - an operation that finds it held is refused at once, or waits up to
    ExecutionOptions.StateLockWait / the stateLockWait parameters.
  New diagnostics: FT3030 StateLocked, FT3031 StateStoreCannotLock,
  FT3032 StateLockFailed (pre-flight) and FT4011 StateLockLost (runtime).
  StateLocks lists and breaks locks for flowthru unlock.
  BREAKING CHANGE: IFlowthruService.CheckAsync, StateMigrator.ApplyAsync,
  NamespaceCleaner.ApplyAsync and AdoptAsync take a stateLockWait before
  the cancellation token; recorded metadata bound to a store without
  ISupportsStateLock is refused (FT3031); a run is refused while a check,
  migrate or clean holds the lock.
  * fix(core): a sibling output rewritten in place has its mark replaced
  When one of a step's outputs failed its AfterWrite checks, or a later
  output failed to publish, a sibling whose new data stands in its store
  and passed its own checks kept its old invalid mark: only a step that
  fully succeeded cleared marks. A rewrite replaces the mark, so such a
  sibling's outcomes are now recorded and its mark cleared. A sibling
  whose staged write was discarded keeps its old data and its old mark,
  and a staging item a failed step wrote stays marked discarded.
  * feat(analyzers)!: judge restrictions at build time, and migrate .Constrain
  FT1102 now also reports a step that writes an item declared .ReadOnly(),
  and the new FT1415 reports a step that reads one declared .WriteOnly(). Both
  read the declaration from source in the same project, or from the
  DeclaredCapabilitiesAttribute the generator now writes with the item's
  Restrictions. FT1403, FT1407 and FT1408 read .ReadOnly() instead of
  .Constrain(t => t with { CanWrite = false }).
  FT1416 reports a leftover .Constrain(…) and says what replaces it; its code
  fix rewrites the mechanical cases (restrictions in place, opt-ins after
  Item.Of), so dotnet format analyzers --diagnostics FT1416 migrates a
  solution.
  * fix(core): a run or check notices a state lock broken since its last renewal
  A run that saved no recorded metadata, and finished within one renewal
  of its lock being broken, never saw that it had lost it. Runs and
  flowthru check now read their locks once before they report, and fail
  with FT4011 when they no longer hold one.
  * feat(cli)!: flowthru check exits with the number of items marked invalid
  flowthru check exited 0 or 1, so cron couldn't tell how much was wrong,
  or tell a failing check from one that couldn't run. It now exits with
  the number of checked items marked invalid when it finishes, capped at
  125, and with 255 when it couldn't check: a bad argument, an unknown
  --item, flows that don't build, refused state, a state lock held or
  lost, an item that couldn't load, or a failed Error resource check.
  The codes live in CheckExitCodes.
  --wait <timeout> waits for the state lock instead of refusing, for runs,
  check, migrate --apply and clean. migrate and clean print a held lock as
  FT3030 and exit 1. flowthru unlock shows who holds each state lock and,
  with --apply, removes holders by id, or with --all resets every record.
  BREAKING CHANGE: flowthru check exits with the mark count (0-125) or 255
  instead of 0/1/2. An Error failure on an input no step writes no longer
  fails the command, since it marks nothing.
  * test(core): keep the pre-flight backstop tests past the new build errors
  FT1102 and FT1415 now report the forbidden uses these tests build on
  purpose to exercise hermetic pre-flight, so the tests suppress them where
  the backstop is what's under test.
  * feat(extensions)!: persistent mediums, and no capacity in adapter traits
  S3, HTTP, EF Core and Google Sheets bindings implement IPersistentMedium, so
  an item declared .Persistent() can bind to them. The EF Core and Sheets
  adapters drop StorageTraits.WriteCapacity/ReadCapacity (removed); their
  capacity stays on the service dependency the scheduler reads. An EF Core
  write through a filtered query now says why it's refused, instead of
  blaming a .Constrain() that no longer exists.
  Tests move to .ReadOnly() and .MaxReaders(1), and the Npgsql streaming-rung
  tests opt their items into .Streamable() and .StreamingSink(), since the
  rung no longer falls back to the adapter.
  * refactor(examples): migrate .Constrain to .ReadOnly() with the FT1416 fix
  The calls were rewritten by dotnet format analyzers --diagnostics FT1416;
  the comments beside them now say a write is a build error.
  * docs: item constraints are restrictions and opt-ins
  The constraining guide, the storage-composition explanation, the skill and
  the glossary describe .ReadOnly(), .WriteOnly(), .MaxWriters(n),
  .MaxReaders(n) and the .Persistent() opt-in. New pages for FT1102, FT1415
  and FT1416; FT3010, FT1403, FT1407, FT1408 and FT3013 updated. The upgrade
  guide lists the removals and renames, the analyzer that migrates them, and
  the opt-ins a bulk transfer's streaming rung now needs. ADRs 0006, 0011,
  0012, 0013 and 0020 carry dated amendments.
  * feat(s3)!: recorded metadata on S3 holds its state lock in a conditionally written object
  S3StorageMedium implements ISupportsStateLock: the lock record is the
  object <key>.lock beside the document, created with If-None-Match: *
  and replaced with If-Match: <etag>, its version the ETag. IS3Gateway
  gains ReadObjectVersion and PutObjectIfVersion for it; the offline
  LocalFileS3Gateway serializes them within the process.
  The lock laws run over the offline gateway and a live bucket (verified
  on MinIO). Not over S3Mock, whose If-Match isn't atomic: concurrent
  replacers all win there.
  BREAKING CHANGE: IS3Gateway has two new members, ReadObjectVersion and
  PutObjectIfVersion, that a custom gateway must implement.
  * chore(core): register FT3030-FT3032 and FT4011 in the analyzer release notes
  * docs: document the state lock and flowthru check's exit codes
  Pages for FT3030, FT3031, FT3032 and FT4011; upgrade-guide entries for
  the check exit codes, the state lock and its API changes, and the
  sibling-output mark; glossary entries for the state lock and the check
  exit code; a root decision record for the lock and exit codes, and a
  dated amendment to the durable-state record.
  * feat(core): give both state stores the same binding and item overloads
  UseCacheStorage(Func<IServiceProvider, IItem<CacheManifest>>) moves from
  IFlowthruBuilder to FlowthruBuilderExtensions, beside the recorded-metadata
  item overload, so both stores take a binding description or a catalog item
  the same way. A catalog item bound per environment is how a state store
  differs per environment.
  * feat(core): read capabilities only from declarations, never from an item's or adapter's type
  IItem isn't an extension surface. .InPlace() exists only for a catalog item
  that opted in; the bulk-transfer streaming rung reads only .Streamable() and
  .StreamingSink(); the native rung reads only .BulkExportable() and
  .BulkImportable(); the sample tier streams only a .Streamable() item. A
  declared bulk import is withheld by .ReadOnly(), no longer by the adapter's
  CanWrite trait. StorageFacets loses BulkExport and BulkImport, and
  ItemExtensions loses TryGetBulkExport and TryGetBulkImport. Publishing still
  picks its own rung, reading a native bulk export and import from the
  binding's medium half.
  The test kit gains TestItems.Capable, which declares exactly the opt-ins it is
  given over a fake adapter; the bulk-transfer and FUnit doubles move onto it.
  * test(efcore): declare the Npgsql transfer doubles instead of implementing IItem
  * feat(core): make .Transient() a typed opt-in on a medium half that deletes
  .Transient() now requires every binding's medium half (or store) to be an
  IDeletableBinding, whose CreateDelete builds the delete Core runs after a run
  that succeeds. An arm that can't delete is a compile error on that arm, as
  with .Persistent(). LocalMedium implements it. The item's delete comes from
  that evidence, not from its adapter's type, so an in-memory item can no longer
  be transient. Like every opt-in, .Transient() comes before .Bind(…). FT3023
  stays as the pre-flight backstop for a delete that declines in the selected
  environment. IDeletableBindingLaws is the new interface's laws kit.
  * feat(analyzers)!: report an opt-in after .Bind and a removed StorageTraits member, with fixes
  FT1417 reports a capability opt-in (.Transient(), .Streamable(), .Staged(), …)
  called after .Bind(…) in a declaration chain, which throws when the catalog is
  built; its fix moves every such opt-in to just before .Bind, keeping their
  order and the chain's layout. FT1418 reports an assignment to a removed
  StorageTraits member (IsPersistent, CanStream, CanAppend, IsTransactional)
  with what replaces it; its fix deletes the assignment, and an initializer
  left empty with it. Both fix a whole solution through dotnet format analyzers.
  FT1201 now keys on IFormatStreamReader<TRow> alone: a format that implements
  it and materialises its input in DeserializeRows is reported. The branch that
  compared the marker with CanStream is gone with the flag.
  * feat(core)!: narrow StorageTraits to CanRead and CanWrite
  IsPersistent, CanStream, CanAppend and IsTransactional are removed. Nothing
  read them: persistence is IPersistentMedium, streaming is IStreamableBinding
  and IFormatStreamReader, the write mode is BindingTraits.WriteMode, and an
  all-or-nothing write is staging, each evidence a declaration opts into. The
  format laws kits lose the CanStream/marker drift law. The tests' adapters were
  migrated with dotnet format analyzers --diagnostics FT1418.
  * refactor(extensions): drop the removed StorageTraits members
  The adapters, media and formats set only CanRead and CanWrite now, and their
  tests assert streaming by IFormatStreamReader instead of CanStream.
  * docs(core): describe IsTransient without a cref to the moved .Transient()
  * feat(examples): keep the hybrid example's state per environment
  SpaceflightsHybridCatalog declares its cache manifest and recorded metadata in
  a StateCatalog whose Bind switches over Deployment, and hands them to the item
  overloads of UseCacheStorage and UseRecordedMetadataStorage, so a Staging run's
  cache never says Production's tables are current. The catalog-developers skill
  explains when to use the binding overload and when the item overload, with the
  example's code.
  * docs(core): explain the binding and item overloads for Flowthru's state stores
  * docs(reference): drop the removed trait columns from the capability matrix
  * docs(extensions): a new data source is a binding; IItem isn't an extension surface
  The first extension surface is bindings and their capability interfaces, not
  item factories. A new section walks through adding a data source, and the
  storage facets entry no longer lists bulk export and import. The Catalog
  Developer glossary adds .Transient() to the capabilities.
  * docs: diagnostics pages for FT1201, FT1417 and FT1418, and the upgrade notes for declared-only capabilities
  * docs(adr): amend the capability, bulk transfer and write-audit-publish decisions for declared-only evidence
  * fix(hooks): the test-coverage stop hook says nothing when it passes
  It printed a notice on every stop: "passed" with the covered projects, or
  "skipped" when nothing under src/ changed. Now it prints only when it blocks,
  or when it couldn't run.
  Claude-Session: https://claude.ai/code/session_015d5tW8mjYnQkaqQQQBfgXo
  * feat(core)!: recorded metadata binds only to stores that persist
  The binding overloads of UseRecordedMetadataStorage and BindRecordedMetadata
  take IBinding<RecordedMetadata, object, IPersistentMedium>, so b.Memory() is a
  compile error there. An item handed to the item overload must be declared
  .Persistent(), or pre-flight refuses it (FT3033). A store that says it can't
  keep state in this host (ISupportsStateStoreCheck) is refused too (FT3034).
  A state store that provisions is provisioned before the first lock write of
  an operation that takes the state lock; a namespace it created is recorded in
  its document, and clean drops it after the namespaces whose records it holds.
  The in-memory adapter no longer holds a state lock. Tests keep recorded
  metadata in the test-only PersistentMemoryMedium from Flowthru.Tests.Kits.
  FileFormat gains Using<TService>() for service-backed media.
  * feat(analyzers)!: report recorded metadata that isn't declared persistent, and untyped BindRecordedMetadata overrides
  FT1419 reports a catalog item handed to UseRecordedMetadataStorage(sp => ...)
  whose declaration isn't .Persistent(); FT1414's fix adds the opt-in. FT1420
  reports a BindRecordedMetadata override that still returns
  IBinding<RecordedMetadata>?; its fix rewrites the return type. Both run under
  dotnet format analyzers --diagnostics.
  * feat(efcore): keep Flowthru's state in an EF Core document store
  modelBuilder.AddFlowthruState() maps one table (Key, Content, Version), and
  b.Json().Using<TContext>().EFCoreDocument(key) keeps a document in a row of
  it. The state lock is a sibling row, <key>.lock: the primary key lets one
  creator win, and the Version concurrency token lets one replacer win.
  A context without migrations gets the table from Flowthru before the first
  state lock; one whose migrations create it owns it. A model without the table,
  migrations without it, or the InMemory provider are refused before the run.
  * feat(examples): keep SpaceflightsStagingSchema's state in PostgreSQL
  ProductionDbContext maps Flowthru's state table, and the recorded metadata and
  cache manifest are EF Core documents in it. The hybrid example's recorded
  metadata is declared .Persistent().
  * style(core): format the recorded-metadata pre-flight errors
  * docs: diagnostics pages for FT1419, FT1420, FT3033 and FT3034; FT3031 names the EF Core document store
  * docs(adr): amend durable state, the state lock and provisioning for persistent recorded metadata and the EF Core state table
  * docs: recorded metadata must persist, and Flowthru's state can live in an EF Core database
  * docs: list the two new pre-flight error cases in the upgrade guide
  * fix(core): FT3025 shows the single-writer store's name as given
  The store identity now names the store the way a user reads it, so the
  message no longer quotes it a second time.
  * fix(efcore): name a SQLite single-writer store by its file
  FT3025 and the runtime backstop said 'Microsoft.EntityFrameworkCore.Sqlite|<path>/main';
  they now say SQLite database '<path>'.
  * docs(diagnostics): show FT3025's message naming the store
  * test(efcore): a context that can't stage beside a staged output fails FT3025 end to end
  * docs(diagnostics): add pages for FT1001-FT1004, FT1101, FT1301 and FT1303
  Rows take the descriptors' titles; FT1101 is an error, not a warning.
  * fix(analyzers): release tracking lists FT1101 as an error, with the descriptors' titles
  * test(analyzers): FT1101 tests say it errors
  * feat(core): FT3025 judges writes through in-place views and bulk transfer targets
  A view a step writes through reports its item's single-writer store, and
  stages only when its binding stages the write and a check judges it, so the
  hermetic pre-flight refuses a staged/direct mix through views too.
  * docs: FT3025 covers writes through in-place views and bulk transfers
  * feat(core): metadata context carries each publish's negotiated rung
  FlowMetadataContext.PublishDecisions lists the rung (in-place, native, copy)
  and reason for every staging item Core publishes, negotiated with no I/O, so
  metadata providers can record it for dry and real runs alike.
  * feat(efcore): a custom save can carry its write mode (EFCoreSave)
  * feat(efcore-bulk): BulkSave strategies carry their write mode
  * refactor(examples): StreamingBulkLoad calls the bulk insert's Write
  * fix(analyzers): clear RS1030, RS1032, CS1591 and CS1574 in the core analyzers
  FT1102 reads a configuration binding declared in another file from
  syntax (b => b.FromConfiguration() inside .Bind), instead of asking the
  compilation for a second semantic model. FT1405's one-sentence message
  drops its trailing period.
  * docs(core): fix unresolved and missing XML-doc references
  * docs(python): fix unresolved crefs and document the generated codeVersion parameter
  * fix(funit): FUnit's own item-test base class doesn't trip FU002
  * test(core): mark the throwing row reader's token EnumeratorCancellation
  * feat(metadata-json): record each publish's rung on its publish step
  A publish step's entry gains publishes: [{staging, item, rung, reason}],
  in the DAG manifest and the run record that embeds it.
  * feat(analyzers): follow helper-built item declarations
  FT1102, FT1414, FT1415, FT1417 and FT1419, and the generated
  DeclaredCapabilitiesAttribute, now read an anchor chain built by a helper
  in the same compilation: an expression-bodied method or property, or one
  whose body is a single return, called at the chain's start, on a type, or
  as an extension method on the anchor; a helper's parameter is followed
  back to its caller's argument. Helpers resolve by name in the symbol
  table, up to eight deep and cycle-safe. Anything more dynamic still falls
  back to pre-flight or run time.
  * feat(metadata-mermaid): label each publish edge with its rung
  The plan and run diagrams, whole and per flow, draw a publish step's edge
  into its item as -->|in-place|, -->|native| or -->|copy|.
  * test(extensions): the S3 and Sheets gateway backends declare no default members
  * test(architecture): test-helper interfaces carry obligations only
  Scans the test assemblies the architecture suite references, the laws
  kits among them.
  * docs: publish rungs are recorded in JSON metadata and drawn in Mermaid
  * feat(core): harden the state lock: cache saves take a writer slot, a probe refuses stores that ignore conditional writes (FT3040), the lease is a host setting
  * feat(cli): --lease sets a command's state lock lease
  * docs(examples): say how SpaceflightsStagingSchema runs without Docker
  * style(core): format strand D changes with CSharpier
  * chore(examples): starters and the repo ignore Flowthru's state and its lock files
  * docs(cli): say what the state lock file is and that it stays
  * feat(efcore): every EF Core item can be fingerprinted with one shared query
  * feat(efcore-npgsql): NpgsqlTable() can be fingerprinted
  * build: default Configuration before dist paths use it
  A build without -c wrote to dist/<project>/<tfm>/ while -c Debug wrote
  to dist/<project>/Debug/<tfm>/, so dotnet format loaded a stale
  CodeFixes DLL. Both now write Debug/.
  * feat(efcore): EF Core items can be .Transient(); the delete empties the table
  * test(efcore-npgsql): deletable laws for EF Core and Npgsql tables on PostgreSQL
  * test(efcore): run the provisioning laws against the EF Core document store
  On SQLite, and on PostgreSQL with the state table in a schema of its
  own, where the namespace laws apply.
  * feat(s3): objects derive a staging object under .staging/ and publish it in place by a server-side copy
  * test(analyzers): FT1419 reads a state catalog in another project from its attributes
  * docs(efcore): fingerprints on every EF Core item, transient tables, saves that carry their write mode
  * docs(adr): EF Core stores delete for .Transient(); a custom save carries its write mode
  * style(analyzers): format ReadOnlyItemOutputAnalyzer
  * style(core): format IFormatRowReader
  * chore(analyzers): register FT3040 in the release tracking table
  * docs: S3 derived staging, the state lock's conditional-write probe (FT3040), cache-save slot and configurable lease
  * style(core): csharpier
  * style(s3): csharpier
  * style(efcore-bulk): csharpier
  * style(efcore-npgsql): csharpier
  * style(efcore): csharpier
  * feat(core): type a format half's writability with IWritableFormat
  A binding can be written when its format half is an IWritableFormat and
  its medium half an IWritableMedium; a store fills both. Json, Text and
  Binary formats, and the directory store, are writable; staged-write and
  streaming-sink formats are writable by their interfaces. A catalog item
  whose binding's halves can't be written is read-only, so hermetic
  pre-flight refuses a step that writes it (FT3013), as does a directory of
  a read-only format. DeclaredCapabilitiesAttribute carries Unwritable for
  the analyzers.
  * feat(extensions): mark writable formats and stores; GQL mutation binding
  Csv, Parquet, Xml, Google Sheets and EF Core write; Excel, HTTP and GraphQL
  queries only read. GqlSingle(...).WithMutation(...) now returns
  GqlWritableSingleBinding, the only GraphQL binding a step may write.
  * feat(analyzers): FT1425 reports a step writing an item that can only be read
  A step output whose binding, in any environment, has a format half that
  isn't an IWritableFormat, a medium half that isn't an IWritableMedium, or a
  store that is neither, fails the build. Each Bind is judged with its own
  file's semantic model and matched to the step outputs at compilation end;
  helper-built declarations are followed, and a catalog in another project
  is judged from the generated attribute's Unwritable.
  * docs: helper-built declarations and typed writability
  FT1425 page; where the analyzers' reading of a declaration stops, on the
  diagnostics README and each affected page; FT3013 covers bindings whose
  halves only read; upgrade-guide entries; a dated amendment to core ADR
  0020.
  * style: format ticket 71 strand B files with CSharpier
  * fix(core): close the pre-merge review's runtime gaps
  - The staged-leftover sweep removes only staging written before every
    other live lock holder started, less a lease (now less a lease without
    a lock), so it never deletes another run's in-flight write.
    ISupportsStagedLeftoverCleanup.RemoveStagedLeftovers takes the cutoff.
  - A save renews the writer slot with the lease; AcquireAsync releases
    what it took when cancelled or failing part-way.
  - StateLocks.BreakAsync keeps live holders unless forced, and reports
    them in StateLockStatus.Refused.
  - Ctrl-C: discards and the check-state save run on their own bounded
    token, so a cancelled run discards its staging and records its marks.
  - A slice pattern, flows: label or flow label that matches nothing fails
    pre-flight with FT3016 (SliceMatchesNothing), suggesting the closest.
  - A second .Bind(...) throws, as a second .Staged(...) does.
  - ExecutionOptions' summaries, the issue URL, and --validation-depth in
    doc comments.
  * fix(cli): refuse flags and arguments that would change nothing
  - Each command accepts only its own flags (plus --env and --help); a flag
    another command takes is a usage error naming the flag and command.
  - --env with no catalog selecting an environment, and an unknown --flow,
    are usage errors (exit 2) instead of a no-op or a stack trace.
  - unlock --apply keeps live holders and says what each is doing, exiting
    1; --force removes them.
  - A cached step prints "(cached)".
  * feat(analyzers): report a declaration that binds twice (FT1426)
  FT1426 reads the declaration chain, into helpers, the way FT1417 does,
  and reports a .Bind(...) on a chain already bound. FT3016 (a slice that
  matches nothing) is registered, and FT1411's description names a
  neutral tag.
  * fix(aws-s3): pin a multipart copy to its source and keep its headers
  Every UploadPartCopy carries CopySourceIfMatch with the source's ETag,
  so a source replaced part-way fails the copy, and the multipart upload
  starts with the source's content headers, user metadata and SSE.
  * fix(xml): forward the staged-leftover cutoff
  * test(mermaid): declare the item-shape test's items through TestItems
  * docs(examples): name --validation-depth, not --depth
  * docs: record the pre-merge sweep's breaking changes and new codes
  FT1426 and FT3016 pages; the upgrade guide's breaking and changed
  behaviour; the slicing guide's --flow, --exclude and errors; clean
  --apply's DROP SCHEMA ... CASCADE and unlock --force in the CLI README;
  --validation-depth throughout.
  * refactor(core): name an item's use limits constraints, as the glossary does
  ItemConstraints already named the concept; the XML docs, the FT1416 title,
  the analyzers' identifiers and the DeclaredCapabilitiesAttribute property
  called it a restriction. The attribute's Restrictions property is now
  Constraints, and the generator writes it under that name.
  * test(efcore): name the anchor-constraining fixture parameter constrain
  * docs: call an item's use limits constraints in the glossary and docs
  * docs(adr): note that the glossary now calls restrictions constraints
  * build(deps): clear the NU1902/NU1903 vulnerable packages
  Pin the patched SQLitePCLRaw.bundle_e_sqlite3 (2.1.14),
  System.Security.Cryptography.Pkcs (9.0.23) and
  Microsoft.AspNetCore.WebUtilities (9.0.23) over the transitive copies
  EF Core Sqlite, EFCore.BulkExtensions and StrawberryShake bring, and
  move Testcontainers to 4.17.0, whose SSH.NET is 2026.0.0. The
  SpaceflightsEFCore template takes EF Core Sqlite 10.0.16, which carries
  the patched SQLite itself.
  * test: build Testcontainers containers with their image
  Testcontainers 4.17 obsoletes the parameterless builders; pass the
  image to the constructor instead.
  * chore(examples): build the staging schema's Postgres with its image
  Testcontainers 4.17 obsoletes the parameterless PostgreSqlBuilder.
  * refactor(efcore): read SQLite's busy code only from a SQLite context
  The document store's retry read SqliteErrorCode by name from any
  provider's DbException. It now reads it only when the context's provider
  is SQLite. DbException.ErrorCode can't replace the by-name read:
  Microsoft.Data.Sqlite leaves it E_FAIL and keeps SQLite's code in its
  own property. A test holds a write lock from another connection and
  asserts the save waits it out.
  * test(core): a project referencing the Flowthru package gets its analyzers
  Flowthru.Tests held only a csproj. Its one test packs the meta-package
  and the Flowthru packages it depends on from their build output into a
  scratch feed, under a version no other build uses, then builds a
  project outside the repository that references only Flowthru from that
  feed. A schema that isn't partial fails that build with FT1001, so the
  analyzers arrive through the packages and not the repository's build
  files. The Roslyn and test-helper references it never used are gone.
  * docs(adr): record that checks are tests and why runs continue past a failure
  The catalog-checks ADR gains a dated amendment: checks are tests kept
  in the code, run at build and run time and never switched off, after
  The Pragmatic Programmer (2nd ed.) Topic 25 and Topic 51, Tip 94, and a
  newly failing check marks an unmarked item as a newly failing test
  would. The failure-propagation ADR says why StopOnFirstError is off by
  default.
  * docs: show the rewrite for a write mode passed beside a bulk save
  The CS1503 from .WithSave(BulkSave.X(), mode) is a deliberate alpha
  break with no code fix; the upgrade guide now says so and shows the
  call before and after.
  * test(kits): name each laws subject; binding laws build the adapter; stronger medium laws
  LawsSubjectAttribute names the implementation a laws subclass runs. IBindingLaws
  builds the adapter, checks the writability markers against StorageTraits.CanWrite
  and round-trips a writable binding's SampleValues. IStorageMediumLaws adds
  truncation, empty payload, non-seekable input and missing-read-as-value laws.
  IFormatSerializerLaws also covers IFormatBase and IFormatRowReader, and
  IStagedBulkImportBindingLaws covers IStagedWrite.
  * test(arch): every implementation runs the kits of its surfaces
  LawsKitCoverageTests pairs each concrete runtime type with the kit surfaces it
  implements and fails a pair no LawsSubject-marked subclass in the mirror test
  project covers. The exemption list is empty; a stale entry fails.
  * test(core): name laws subjects; binding laws sample values
  * test(funit): run the kits of every FUnit implementation
  * test(aws.s3): run the kits of every AWS.S3 implementation
  * test(csv): run the kits of every Csv implementation
  * test(duckdb): run the kits of every DuckDB implementation
  * test(efcore.bulk): run the kits of every EFCore.Bulk implementation
  * test(efcore.npgsql): run the kits of every EFCore.Npgsql implementation
  * test(efcore): run the kits of every EFCore implementation
  * test(excel): run the kits of every Excel implementation
  * test(google.sheets): run the kits of every Google.Sheets implementation
  * test(gql): run the kits of every GQL implementation
  * test(http): run the kits of every Http implementation
  * test(metadata.diagnostics): run the kits of every Metadata.Diagnostics implementation
  * test(metadata.json): run the kits of every Metadata.Json implementation
  * test(metadata.mermaid): run the kits of every Metadata.Mermaid implementation
  * test(parquet): run the kits of every Parquet implementation
  * test(python): run the kits of every Python implementation
  * test(xml): run the kits of every Xml implementation
  * test(misc.dataframes): run the kits of every Misc.DataFrames implementation
  * docs: every implementation runs its kits, named with LawsSubject
  ADR 0037 records the gate, the binding laws that build the adapter and the
  stronger medium laws; ADR 0031's considered option points at it. The extension
  and test guides say implementations must subclass their kits, and the upgrade
  guide lists the kit changes.
  * feat(core): list each catalog item's effective binding, secrets redacted
  CatalogInspector lists every registered catalog, state catalogs included,
  with each item's type, effective binding in the selected environment (format,
  medium, resolved values and the configuration key behind each override,
  ignored configuration keys), constraints, opt-ins, staging item and doc-comment
  metadata. Values under secret-like keys, connection strings and URI
  credentials and queries are redacted in Core, so no consumer prints one.
  * feat(cli): catalog list shows the catalog; the matrix moves to catalog checks
  catalog list prints every registered catalog's items with their bindings in
  the environment and exits 1 when an item can't be bound. The check-timing
  matrix it used to print is catalog checks. catalog with any other subcommand
  is a usage error.
  * docs: catalog list lists the catalog, catalog checks prints the matrix
  Amend core ADR 0011 with the listing and its redaction rule, point the
  check-timing references at catalog checks, and record the breaking change in
  the upgrade guide.
  * feat(core): record the tables runs create, and clean only what Flowthru owns
  Provisioning now reports each table it created with the provider's identity
  for it, and Core records them as table ownership records (recorded metadata
  version 4, OwnedTables). clean drops owned tables explicitly, then each owned
  namespace once it is empty, never with what it holds; Flowthru's own state
  table goes last, and only once its records are settled. A version 3 document
  migrates by marking created namespaces TablesUnrecorded, so clean still
  claims the declared items' tables in them.
  * feat(cli): list each table and schema clean would drop
  * feat(efcore): own the tables provisioning creates on PostgreSQL and SQLite
  A PostgreSQL table is identified by its pg_class OID and a SQLite table by
  the SHA-256 of its definition. DropTable and DropNamespace recheck the
  identity in the dropping transaction and never cascade: a schema that still
  holds something is refused.
  * test(examples): clean drops the tables runs created in SpaceflightsStagingSchema
  * docs: clean drops the tables Flowthru created, then empty schemas, never CASCADE
  * test(efcore): read a staging item's invalid mark from InvalidItems, not the whole document
  * refactor(core)!: pass the run's state down and keep marks in a ledger of their own
  Replace the ambient check cache, check-run scope, lock session, observation
  log and staging redirect with one RunState, opened once for a run and for
  flowthru check, and a StepRun per step. Marks move out of CheckCache into a
  MarkLedger loaded from recorded metadata alone, so a lost cache manifest no
  longer loses them. Saves of state documents name their StateWriteLock; the
  lock's waits run on its clock. A failed Error resource check marks the items
  written through it. IInvalidItemRecorder is removed. Cleanup, observation and
  staged-session failures log through ILogger.
  * feat(generators)!: emit steps that load and save through their run
  * fix(cli): count a failed resource check in check's exit code, not as 255
  * refactor(extensions)!: run Python and DuckDB steps against their step run
  * test: run steps against explicit run state and move lock tests to a fake clock
  * docs: record explicit run state, the mark ledger and counted resource checks
  * style: format the run-state changes with CSharpier
  * feat(core): fail pre-flight on item labels two declarations share
  Every item property of each registered catalog is read, and a label
  more than one declaration names is a DuplicateLabel (FT3007) with scope
  "item", listing each Catalog.Property. An environment catalog counts its
  selected environment's declarations, and an alias is one declaration.
  * feat(core)!: run "should exist" by default and make CheckAt.Auto a flag
  Every item runs "should exist" without declaring it, so an input or a
  configuration section that is missing fails pre-flight. It resolves only
  where there is stored data to probe; .WithoutCheckExists() opts out, and
  an item with no .Bind carries no default. A configuration item whose
  section is missing now fails its load instead of binding new T(), and
  configuration items' built-ins run at Hermetic depth.
  CheckAt.Auto is now 1 << 6 and means the derived timings everywhere,
  never OnDemand, so Auto | OnDemand adds on-demand. Observations and the
  read-side built-ins on written items no longer run on demand under Auto.
  A grouped check meets its group by intersection; when only one side
  holds Auto and the other names a timing outside it, the declaration
  throws. CheckTimings.None replaces Auto as the empty set.
  BREAKING CHANGE: CheckAt.Auto is no longer 0; ResolvedTimings.Unhonored
  and BuiltinChecks.Possible report CheckTimings.None for nothing.
  * fix(cli): say to add OnDemand beside Auto when no check runs on demand
  * feat(analyzers): report a redundant .CheckExists() (FT1427) and a restated Auto set (FT1428)
  The timing analyzers read CheckAt.Auto as the flag it now is. FT1409
  also reports a grouped check whose at: and its group's meet only
  depending on the item's role (one side holds Auto, the other names a
  timing outside it). FT1427 warns about a .CheckExists() at Auto, which
  every item runs already. FT1428 suggests CheckAt.Auto for an explicit
  set on a .ReadOnly() item that spells out what Auto derives there.
  * feat(analyzers): remove a redundant .CheckExists() and write restated timings as Auto
  Ft1427RemoveCheckExistsFix removes the call with its line, keeping a
  comment above it. CheckTimingNarrowFix fixes FT1428 by writing Auto
  beside the timings it doesn't derive, and the narrowing fixes keep the
  Auto flag when they rewrite an at:.
  * test(core): default "should exist", additive Auto, missing configuration and duplicate item labels
  * test(analyzers): FT1427, FT1428 and FT1409's role-dependent groups, with Auto as a flag
  * test(cli): ask for on-demand observations with Auto | OnDemand
  * test(funit): drop restated .CheckExists() and opt the bare item out of the default
  * test(efcore): drop a .CheckExists() the default runs
  * refactor(examples): drop the .CheckExists() calls every item now runs by default
  Applied with dotnet format analyzers --diagnostics FT1427.
  * fix(examples): ask for Auto plus OnDemand where SpaceflightsFUnit meant both
  Auto | OnDemand used to mean only OnDemand, so the raw companies group
  spelled the derived timings out by hand. With Auto a flag, it and the
  observations and the intermediate row check that should keep running in
  flowthru check say Auto | OnDemand.
  * docs(adr): "should exist" is on by default, and CheckAt.Auto is a flag that combines
  * docs(diagnostics): FT1427, FT1428 and FT3007 pages; FT1409 covers role-dependent groups
  * docs(examples): examples rely on the default "should exist" and write Auto | OnDemand
  * docs: the default "should exist", additive Auto and duplicate item labels, with their breaking changes
  * style: format ticket 74 files with CSharpier
  * test(core): drive the fake clock through lock releases and contended waits
  A release or acquire that collides with a renewal pauses on the lock's
  clock before retrying; on a fake clock that pause never ends unless the
  test moves time on.
  * fix(core): a directory save refuses keys its load can't read back
  A DirectoryStorageAdapter save wrote entries Load never reads: keys in a
  subdirectory (Load reads the top level only) and names outside the file
  pattern. Such a save now fails before writing anything, naming the key
  and why. The save-safety tests that pinned subdirectory writes now pin
  the refusal.
  * fix(efcore): the document store refuses bytes it can't keep as text
  EFCoreDocumentStore keeps a document as UTF-8 text, so a binary payload
  came back mangled or empty, and a leading byte-order mark was dropped. A
  write whose bytes aren't valid UTF-8, or contain NUL, now fails before
  anything is stored, naming the document; text, a byte-order mark
  included, reads back byte for byte.
  * test(kits): a medium keeps binary bytes or refuses them as a value
  IStorageMediumLaws states its payload contract: every writable medium
  keeps NUL-free UTF-8 text, and may refuse other bytes only as a failed
  write that leaves what it held. A new law writes every byte value and
  checks the medium either reads them back exactly or refused them.
  * docs: directory saves and EF Core documents refuse what they can't keep
  * feat(core): local bindings name their root
  A local binding names the directory it sits under, as an S3 binding names
  its bucket: b.Csv().OnLocal(Roots.Data).At("_01_Raw/companies.csv").
  The host binds each root (flowthru.BindRoot(root, directory)) and
  configuration can set or move it under Flowthru:Roots:<Name>. A root a
  binding names that nothing binds fails pre-flight (FT3019), naming every
  item on it. AtPath keeps only absolute paths; a relative one fails when the
  item binds.
  UseDataRoot, its DataRoot singleton and BindingContext's dataRoot are
  removed. BindingContext.WithRoot binds a root for a hand-built catalog, and
  BindingContext.ResolvePath(root, path) resolves a local path from the
  binding's own root. The local medium's configurable keys are Root and Path.
  catalog list shows each root's name and resolved directory. The state
  stores keep their .flowthru/ defaults, now on an internal working-directory
  root.
  * feat(analyzers): FT1421 relative AtPath and FT1422 removed data root
  FT1421 reports .AtPath with a relative path the compiler can read, on a
  file format or a directory binding. FT1422 reports the removed data root:
  UseDataRoot(…) on a Flowthru builder and dataRoot: on new BindingContext(…).
  One code fix rewrites all three onto LocalRoot.Data (OnLocal(…).At(…),
  BindRoot(LocalRoot.Data, …), .WithRoot(LocalRoot.Data, …)) and adds the
  using, so dotnet format analyzers --diagnostics FT1421 FT1422 migrates a
  solution. [JsonItem] generates OnLocal(LocalRoot.Data) for a relative path.
  * feat(cli): catalog list shows a local binding's root and directory
  * docs(extensions): bind local examples on a root
  * feat(core): an override that reaches nothing fails pre-flight (FT3017)
  Bindings declare the configuration keys they read (IBinding<T>.AcceptedKeys,
  abstract on Medium, FileFormat and StoreBinding). Pre-flight fails a
  Flowthru:Catalog section whose label names no item, or a key the item's
  binding in the selected environment doesn't read. The catalog listing
  judges ignored keys by the same rule, and the duplicate-label check and
  this one share one enumeration of the registered catalogs' items.
  * feat(cli): catalog list marks keys and labels that reach nothing
  * feat(extensions): stock bindings declare the configuration keys they read
  * test(kits): IBindingLaws checks every key WithValues reads is accepted
  * test(core): overrides that reach nothing, and test bindings declare their keys
  * test(extensions): S3 Path and CSV NullValues overrides, EF Core document binding laws
  * docs: FT3017, the accepted-keys obligation, and the upgrade notes
  * fix(core): a binding's root survives a round trip through its values
  The working-directory root behind the state store defaults has a reserved
  name, which LocalRoot.Named rejects. Reading a Root value back now accepts
  it, so WithValues keeps the defaults on their root.
  * fix(analyzers): FT1421 reads an interpolated path's relative start
  $"_03_Primary/{name}.parquet" is relative whatever fills the hole, so FT1421
  reports it and its code fix moves it onto LocalRoot.Data.
  * fix(cli): catalog list shows a binding's root before its path
  Root comes first in a local binding's values, so the documented sample
  matches the output. Tests cover a root configuration moved.
  * test(core): bind roots in tests, and cover roots end to end
  Catalogs built in tests bind LocalRoot.Data (TestItems binds it by default).
  Data-root tests become root tests: two roots resolve apart, configuration
  moves a root, an unbound root fails pre-flight once with its items, and
  binding a root twice to different directories throws. The FT1421/FT1422
  code fixes migrated the remaining declarations.
  * test(extensions): move relative AtPath declarations onto LocalRoot.Data
  Applied with dotnet format analyzers --diagnostics FT1421 FT1422.
  * refactor(examples): local items name their root and hosts bind it
  dotnet format analyzers --diagnostics FT1421 FT1422 moved every relative
  AtPath onto LocalRoot.Data and UseDataRoot to BindRoot. The
  SpaceflightsDistributed host, which has no analyzer reference, and the
  comments that described the data root were edited by hand.
  * docs(core): amend ADR 0011 for named roots, and document FT1421, FT1422, FT3019
  * docs: local bindings name their root in guides, skills and the glossary
  Adds Root to the examples glossary and the breaking changes to the upgrade
  guide. Every relative AtPath sample now names LocalRoot.Data, and hosts
  call BindRoot.
  * test(extensions): binding values carry the item's root
  * test(core): name tests for roots, not the data root
  * style: format the root changes with CSharpier
  * docs: sync snippets with the formatted examples
  * feat(core): pre-flight fails a configured root nothing uses (FT3018)
  FT3017 judges Flowthru:Catalog only. A Flowthru:Roots:<Name> that no
  BindRoot, item or state store uses moves nothing, so pre-flight reports it
  with the roots in use and the closest name. A declaration keeps its binding
  failure, so an item on an unbound root still counts its root as in use.
  * test(core): a mistyped Flowthru:Roots name fails pre-flight with a suggestion
  * docs: document FT3018
  * fix(examples): WideTransformBenchmark's sized shards sit on LocalRoot.Data
  Their paths are built at run time, so FT1421 couldn't see them and the
  run failed when the items bound. Program comments that still described
  relative AtPath values now name the root.
  * docs: sync snippets with the example comments
  * docs(examples): FailsToLoad is only for items that opted out of "should exist

### ❤️ Thank You

- Spencer Elkington

## 0.31.0 (2026-12-12)

### 🚀 Features

- ⚠️  **catalog:** items bind per environment, declare checks, and test them with FUnit ([#171](https://github.com/chaoticgoodcomputing/flowthru/pull/171))

### 🩹 Fixes

- run the link interceptor on synthesized reference pages ([#170](https://github.com/chaoticgoodcomputing/flowthru/pull/170), [#162](https://github.com/chaoticgoodcomputing/flowthru/issues/162))

### ⚠️  Breaking Changes

- **catalog:** items bind per environment, declare checks, and test them with FUnit  ([#171](https://github.com/chaoticgoodcomputing/flowthru/pull/171))
  CsvItemFactoryExtensions, ExcelItemFactoryExtensions,
  ParquetItemFactoryExtensions, XmlItemFactoryExtensions,
  EFCoreItemFactoryExtensions and GoogleSheetsItemFactoryExtensions are
  deleted. Declare the item with Item.Of<T>(…).Bind(b => …) instead.
  * feat(core)!: retire ItemFactory and items built directly from an adapter
  A catalog declaration is now the only way to build an item. ItemFactory and
  HandBuiltCatalogExtensions.WithChecks are deleted, and the Item<T>
  constructor over an adapter is internal. Every item now has capabilities
  (none unless its declaration opts in), so AsStream() and InPlace() no
  longer infer them from the adapter type: a view needs the opt-in.
  BREAKING CHANGE: ItemFactory (Enumerable, Singleton, Directory, Bind) and
  item.WithChecks(…) are gone, and new Item<T>(label, adapter, …) no longer
  compiles. Declare items in a catalog with Declare(Item.Of<T>(…)…Bind(…));
  bind a hand-built catalog with WithBindingContext(…).
  * docs: retire ItemFactory from guides, skills and ADRs
  The upgrade guide gains a section with the replacement for every
  ItemFactory form, what changes when an item moves into a catalog, and why
  there is no automatic fix. The EF Core guide, FT3013 and the catalog
  developer skill drop their ItemFactory and WithChecks advice, and ADRs
  0008, 0011 and 0012 get dated amendments.
  * feat(efcore): fingerprint an EF Core table from its binding
  EFCoreTableBinding gains WithFingerprintColumn(…) for DateTime and
  DateTime? columns, so a catalog item can join the cache plan without a
  hand-built adapter. The selector is checked when the item is declared, the
  binding reports the column as FingerprintColumn, and the adapter it builds
  still names its single-writer store.
  * test(efcore): fingerprint declared EF Core table items
  Declared items with and without a fingerprint column, the nullable
  overload, a refused selector, the reported value, the single-writer laws
  over the binding's adapter, and FT3025 refusing a fingerprinted output
  beside a staged one.
  * docs: document fingerprinted EF Core tables
  The EF Core guide, README and skill show WithFingerprintColumn(…) on an
  EFCoreTable() binding, the upgrade guide drops the custom-binding
  workaround, and ADR 0032 notes that the direct factories it kept are
  retired.
  * feat(core): a state store keeps a conditionally written lock record
  ISupportsStateLock is what every store holding recorded metadata must
  offer: a small record beside the document, read with a version and
  written only while that version is current, atomically against every
  other writer. Core builds the state lock on it.
  The local file medium keeps it in '<path>.lock', compared and written
  under a brief operating-system lock; the in-memory adapter keeps it in
  the instance. ISupportsStateLockLaws states the contract.
  * feat(core)!: judge item constraints from the declaration, not the adapter
  .Constrain(Func<StorageTraits, StorageTraits>) is removed. An item's
  restrictions are declared values on the anchor (.ReadOnly(), .WriteOnly(),
  .MaxWriters(n), .MaxReaders(n)) and any binding satisfies them, so hermetic
  pre-flight (FT3010) decides them from the declaration without the adapter.
  Requiring persistence is the .Persistent() opt-in, checked by the typed Bind
  against IPersistentMedium on every arm's medium half.
  Bulk-transfer negotiation reads declared evidence only: the streaming rung
  needs .Streamable() on the source and .StreamingSink() on the target.
  BREAKING CHANGE: Constrain, ItemConstraints.Apply/Unsatisfied,
  StorageTraits.WriteCapacity/ReadCapacity are removed;
  ConstraintUnsatisfied.Trait and ConstraintViolated.TraitName are renamed
  Constraint.
  * feat(core)!: runs and flowthru check hold a state lock on recorded metadata
  A check that judged stored data while a step rewrote it could put back
  failures the rewrite cleared, and two saves of one document that
  interleaved lost one of them. Every recorded-metadata document now has a
  state lock, built on its store's lock record:
  - a run that writes holds it shared, from before it reads the marks
    until it has saved them; runs overlap, and each save takes the
    document's writer slot, so concurrent runs lose none of each other's
    saves;
  - flowthru check, migrate --apply, clean --apply and clean adopt hold it
    alone;
  - holders lease it for 30 s and renew it every 10 s; a lapsed entry is
    dropped by the next operation, so a dead process blocks for one lease;
  - an operation that finds it held is refused at once, or waits up to
    ExecutionOptions.StateLockWait / the stateLockWait parameters.
  New diagnostics: FT3030 StateLocked, FT3031 StateStoreCannotLock,
  FT3032 StateLockFailed (pre-flight) and FT4011 StateLockLost (runtime).
  StateLocks lists and breaks locks for flowthru unlock.
  BREAKING CHANGE: IFlowthruService.CheckAsync, StateMigrator.ApplyAsync,
  NamespaceCleaner.ApplyAsync and AdoptAsync take a stateLockWait before
  the cancellation token; recorded metadata bound to a store without
  ISupportsStateLock is refused (FT3031); a run is refused while a check,
  migrate or clean holds the lock.
  * fix(core): a sibling output rewritten in place has its mark replaced
  When one of a step's outputs failed its AfterWrite checks, or a later
  output failed to publish, a sibling whose new data stands in its store
  and passed its own checks kept its old invalid mark: only a step that
  fully succeeded cleared marks. A rewrite replaces the mark, so such a
  sibling's outcomes are now recorded and its mark cleared. A sibling
  whose staged write was discarded keeps its old data and its old mark,
  and a staging item a failed step wrote stays marked discarded.
  * feat(analyzers)!: judge restrictions at build time, and migrate .Constrain
  FT1102 now also reports a step that writes an item declared .ReadOnly(),
  and the new FT1415 reports a step that reads one declared .WriteOnly(). Both
  read the declaration from source in the same project, or from the
  DeclaredCapabilitiesAttribute the generator now writes with the item's
  Restrictions. FT1403, FT1407 and FT1408 read .ReadOnly() instead of
  .Constrain(t => t with { CanWrite = false }).
  FT1416 reports a leftover .Constrain(…) and says what replaces it; its code
  fix rewrites the mechanical cases (restrictions in place, opt-ins after
  Item.Of), so dotnet format analyzers --diagnostics FT1416 migrates a
  solution.
  * fix(core): a run or check notices a state lock broken since its last renewal
  A run that saved no recorded metadata, and finished within one renewal
  of its lock being broken, never saw that it had lost it. Runs and
  flowthru check now read their locks once before they report, and fail
  with FT4011 when they no longer hold one.
  * feat(cli)!: flowthru check exits with the number of items marked invalid
  flowthru check exited 0 or 1, so cron couldn't tell how much was wrong,
  or tell a failing check from one that couldn't run. It now exits with
  the number of checked items marked invalid when it finishes, capped at
  125, and with 255 when it couldn't check: a bad argument, an unknown
  --item, flows that don't build, refused state, a state lock held or
  lost, an item that couldn't load, or a failed Error resource check.
  The codes live in CheckExitCodes.
  --wait <timeout> waits for the state lock instead of refusing, for runs,
  check, migrate --apply and clean. migrate and clean print a held lock as
  FT3030 and exit 1. flowthru unlock shows who holds each state lock and,
  with --apply, removes holders by id, or with --all resets every record.
  BREAKING CHANGE: flowthru check exits with the mark count (0-125) or 255
  instead of 0/1/2. An Error failure on an input no step writes no longer
  fails the command, since it marks nothing.
  * test(core): keep the pre-flight backstop tests past the new build errors
  FT1102 and FT1415 now report the forbidden uses these tests build on
  purpose to exercise hermetic pre-flight, so the tests suppress them where
  the backstop is what's under test.
  * feat(extensions)!: persistent mediums, and no capacity in adapter traits
  S3, HTTP, EF Core and Google Sheets bindings implement IPersistentMedium, so
  an item declared .Persistent() can bind to them. The EF Core and Sheets
  adapters drop StorageTraits.WriteCapacity/ReadCapacity (removed); their
  capacity stays on the service dependency the scheduler reads. An EF Core
  write through a filtered query now says why it's refused, instead of
  blaming a .Constrain() that no longer exists.
  Tests move to .ReadOnly() and .MaxReaders(1), and the Npgsql streaming-rung
  tests opt their items into .Streamable() and .StreamingSink(), since the
  rung no longer falls back to the adapter.
  * refactor(examples): migrate .Constrain to .ReadOnly() with the FT1416 fix
  The calls were rewritten by dotnet format analyzers --diagnostics FT1416;
  the comments beside them now say a write is a build error.
  * docs: item constraints are restrictions and opt-ins
  The constraining guide, the storage-composition explanation, the skill and
  the glossary describe .ReadOnly(), .WriteOnly(), .MaxWriters(n),
  .MaxReaders(n) and the .Persistent() opt-in. New pages for FT1102, FT1415
  and FT1416; FT3010, FT1403, FT1407, FT1408 and FT3013 updated. The upgrade
  guide lists the removals and renames, the analyzer that migrates them, and
  the opt-ins a bulk transfer's streaming rung now needs. ADRs 0006, 0011,
  0012, 0013 and 0020 carry dated amendments.
  * feat(s3)!: recorded metadata on S3 holds its state lock in a conditionally written object
  S3StorageMedium implements ISupportsStateLock: the lock record is the
  object <key>.lock beside the document, created with If-None-Match: *
  and replaced with If-Match: <etag>, its version the ETag. IS3Gateway
  gains ReadObjectVersion and PutObjectIfVersion for it; the offline
  LocalFileS3Gateway serializes them within the process.
  The lock laws run over the offline gateway and a live bucket (verified
  on MinIO). Not over S3Mock, whose If-Match isn't atomic: concurrent
  replacers all win there.
  BREAKING CHANGE: IS3Gateway has two new members, ReadObjectVersion and
  PutObjectIfVersion, that a custom gateway must implement.
  * chore(core): register FT3030-FT3032 and FT4011 in the analyzer release notes
  * docs: document the state lock and flowthru check's exit codes
  Pages for FT3030, FT3031, FT3032 and FT4011; upgrade-guide entries for
  the check exit codes, the state lock and its API changes, and the
  sibling-output mark; glossary entries for the state lock and the check
  exit code; a root decision record for the lock and exit codes, and a
  dated amendment to the durable-state record.
  * feat(core): give both state stores the same binding and item overloads
  UseCacheStorage(Func<IServiceProvider, IItem<CacheManifest>>) moves from
  IFlowthruBuilder to FlowthruBuilderExtensions, beside the recorded-metadata
  item overload, so both stores take a binding description or a catalog item
  the same way. A catalog item bound per environment is how a state store
  differs per environment.
  * feat(core): read capabilities only from declarations, never from an item's or adapter's type
  IItem isn't an extension surface. .InPlace() exists only for a catalog item
  that opted in; the bulk-transfer streaming rung reads only .Streamable() and
  .StreamingSink(); the native rung reads only .BulkExportable() and
  .BulkImportable(); the sample tier streams only a .Streamable() item. A
  declared bulk import is withheld by .ReadOnly(), no longer by the adapter's
  CanWrite trait. StorageFacets loses BulkExport and BulkImport, and
  ItemExtensions loses TryGetBulkExport and TryGetBulkImport. Publishing still
  picks its own rung, reading a native bulk export and import from the
  binding's medium half.
  The test kit gains TestItems.Capable, which declares exactly the opt-ins it is
  given over a fake adapter; the bulk-transfer and FUnit doubles move onto it.
  * test(efcore): declare the Npgsql transfer doubles instead of implementing IItem
  * feat(core): make .Transient() a typed opt-in on a medium half that deletes
  .Transient() now requires every binding's medium half (or store) to be an
  IDeletableBinding, whose CreateDelete builds the delete Core runs after a run
  that succeeds. An arm that can't delete is a compile error on that arm, as
  with .Persistent(). LocalMedium implements it. The item's delete comes from
  that evidence, not from its adapter's type, so an in-memory item can no longer
  be transient. Like every opt-in, .Transient() comes before .Bind(…). FT3023
  stays as the pre-flight backstop for a delete that declines in the selected
  environment. IDeletableBindingLaws is the new interface's laws kit.
  * feat(analyzers)!: report an opt-in after .Bind and a removed StorageTraits member, with fixes
  FT1417 reports a capability opt-in (.Transient(), .Streamable(), .Staged(), …)
  called after .Bind(…) in a declaration chain, which throws when the catalog is
  built; its fix moves every such opt-in to just before .Bind, keeping their
  order and the chain's layout. FT1418 reports an assignment to a removed
  StorageTraits member (IsPersistent, CanStream, CanAppend, IsTransactional)
  with what replaces it; its fix deletes the assignment, and an initializer
  left empty with it. Both fix a whole solution through dotnet format analyzers.
  FT1201 now keys on IFormatStreamReader<TRow> alone: a format that implements
  it and materialises its input in DeserializeRows is reported. The branch that
  compared the marker with CanStream is gone with the flag.
  * feat(core)!: narrow StorageTraits to CanRead and CanWrite
  IsPersistent, CanStream, CanAppend and IsTransactional are removed. Nothing
  read them: persistence is IPersistentMedium, streaming is IStreamableBinding
  and IFormatStreamReader, the write mode is BindingTraits.WriteMode, and an
  all-or-nothing write is staging, each evidence a declaration opts into. The
  format laws kits lose the CanStream/marker drift law. The tests' adapters were
  migrated with dotnet format analyzers --diagnostics FT1418.
  * refactor(extensions): drop the removed StorageTraits members
  The adapters, media and formats set only CanRead and CanWrite now, and their
  tests assert streaming by IFormatStreamReader instead of CanStream.
  * docs(core): describe IsTransient without a cref to the moved .Transient()
  * feat(examples): keep the hybrid example's state per environment
  SpaceflightsHybridCatalog declares its cache manifest and recorded metadata in
  a StateCatalog whose Bind switches over Deployment, and hands them to the item
  overloads of UseCacheStorage and UseRecordedMetadataStorage, so a Staging run's
  cache never says Production's tables are current. The catalog-developers skill
  explains when to use the binding overload and when the item overload, with the
  example's code.
  * docs(core): explain the binding and item overloads for Flowthru's state stores
  * docs(reference): drop the removed trait columns from the capability matrix
  * docs(extensions): a new data source is a binding; IItem isn't an extension surface
  The first extension surface is bindings and their capability interfaces, not
  item factories. A new section walks through adding a data source, and the
  storage facets entry no longer lists bulk export and import. The Catalog
  Developer glossary adds .Transient() to the capabilities.
  * docs: diagnostics pages for FT1201, FT1417 and FT1418, and the upgrade notes for declared-only capabilities
  * docs(adr): amend the capability, bulk transfer and write-audit-publish decisions for declared-only evidence
  * fix(hooks): the test-coverage stop hook says nothing when it passes
  It printed a notice on every stop: "passed" with the covered projects, or
  "skipped" when nothing under src/ changed. Now it prints only when it blocks,
  or when it couldn't run.
  Claude-Session: https://claude.ai/code/session_015d5tW8mjYnQkaqQQQBfgXo
  * feat(core)!: recorded metadata binds only to stores that persist
  The binding overloads of UseRecordedMetadataStorage and BindRecordedMetadata
  take IBinding<RecordedMetadata, object, IPersistentMedium>, so b.Memory() is a
  compile error there. An item handed to the item overload must be declared
  .Persistent(), or pre-flight refuses it (FT3033). A store that says it can't
  keep state in this host (ISupportsStateStoreCheck) is refused too (FT3034).
  A state store that provisions is provisioned before the first lock write of
  an operation that takes the state lock; a namespace it created is recorded in
  its document, and clean drops it after the namespaces whose records it holds.
  The in-memory adapter no longer holds a state lock. Tests keep recorded
  metadata in the test-only PersistentMemoryMedium from Flowthru.Tests.Kits.
  FileFormat gains Using<TService>() for service-backed media.
  * feat(analyzers)!: report recorded metadata that isn't declared persistent, and untyped BindRecordedMetadata overrides
  FT1419 reports a catalog item handed to UseRecordedMetadataStorage(sp => ...)
  whose declaration isn't .Persistent(); FT1414's fix adds the opt-in. FT1420
  reports a BindRecordedMetadata override that still returns
  IBinding<RecordedMetadata>?; its fix rewrites the return type. Both run under
  dotnet format analyzers --diagnostics.
  * feat(efcore): keep Flowthru's state in an EF Core document store
  modelBuilder.AddFlowthruState() maps one table (Key, Content, Version), and
  b.Json().Using<TContext>().EFCoreDocument(key) keeps a document in a row of
  it. The state lock is a sibling row, <key>.lock: the primary key lets one
  creator win, and the Version concurrency token lets one replacer win.
  A context without migrations gets the table from Flowthru before the first
  state lock; one whose migrations create it owns it. A model without the table,
  migrations without it, or the InMemory provider are refused before the run.
  * feat(examples): keep SpaceflightsStagingSchema's state in PostgreSQL
  ProductionDbContext maps Flowthru's state table, and the recorded metadata and
  cache manifest are EF Core documents in it. The hybrid example's recorded
  metadata is declared .Persistent().
  * style(core): format the recorded-metadata pre-flight errors
  * docs: diagnostics pages for FT1419, FT1420, FT3033 and FT3034; FT3031 names the EF Core document store
  * docs(adr): amend durable state, the state lock and provisioning for persistent recorded metadata and the EF Core state table
  * docs: recorded metadata must persist, and Flowthru's state can live in an EF Core database
  * docs: list the two new pre-flight error cases in the upgrade guide
  * fix(core): FT3025 shows the single-writer store's name as given
  The store identity now names the store the way a user reads it, so the
  message no longer quotes it a second time.
  * fix(efcore): name a SQLite single-writer store by its file
  FT3025 and the runtime backstop said 'Microsoft.EntityFrameworkCore.Sqlite|<path>/main';
  they now say SQLite database '<path>'.
  * docs(diagnostics): show FT3025's message naming the store
  * test(efcore): a context that can't stage beside a staged output fails FT3025 end to end
  * docs(diagnostics): add pages for FT1001-FT1004, FT1101, FT1301 and FT1303
  Rows take the descriptors' titles; FT1101 is an error, not a warning.
  * fix(analyzers): release tracking lists FT1101 as an error, with the descriptors' titles
  * test(analyzers): FT1101 tests say it errors
  * feat(core): FT3025 judges writes through in-place views and bulk transfer targets
  A view a step writes through reports its item's single-writer store, and
  stages only when its binding stages the write and a check judges it, so the
  hermetic pre-flight refuses a staged/direct mix through views too.
  * docs: FT3025 covers writes through in-place views and bulk transfers
  * feat(core): metadata context carries each publish's negotiated rung
  FlowMetadataContext.PublishDecisions lists the rung (in-place, native, copy)
  and reason for every staging item Core publishes, negotiated with no I/O, so
  metadata providers can record it for dry and real runs alike.
  * feat(efcore): a custom save can carry its write mode (EFCoreSave)
  * feat(efcore-bulk): BulkSave strategies carry their write mode
  * refactor(examples): StreamingBulkLoad calls the bulk insert's Write
  * fix(analyzers): clear RS1030, RS1032, CS1591 and CS1574 in the core analyzers
  FT1102 reads a configuration binding declared in another file from
  syntax (b => b.FromConfiguration() inside .Bind), instead of asking the
  compilation for a second semantic model. FT1405's one-sentence message
  drops its trailing period.
  * docs(core): fix unresolved and missing XML-doc references
  * docs(python): fix unresolved crefs and document the generated codeVersion parameter
  * fix(funit): FUnit's own item-test base class doesn't trip FU002
  * test(core): mark the throwing row reader's token EnumeratorCancellation
  * feat(metadata-json): record each publish's rung on its publish step
  A publish step's entry gains publishes: [{staging, item, rung, reason}],
  in the DAG manifest and the run record that embeds it.
  * feat(analyzers): follow helper-built item declarations
  FT1102, FT1414, FT1415, FT1417 and FT1419, and the generated
  DeclaredCapabilitiesAttribute, now read an anchor chain built by a helper
  in the same compilation: an expression-bodied method or property, or one
  whose body is a single return, called at the chain's start, on a type, or
  as an extension method on the anchor; a helper's parameter is followed
  back to its caller's argument. Helpers resolve by name in the symbol
  table, up to eight deep and cycle-safe. Anything more dynamic still falls
  back to pre-flight or run time.
  * feat(metadata-mermaid): label each publish edge with its rung
  The plan and run diagrams, whole and per flow, draw a publish step's edge
  into its item as -->|in-place|, -->|native| or -->|copy|.
  * test(extensions): the S3 and Sheets gateway backends declare no default members
  * test(architecture): test-helper interfaces carry obligations only
  Scans the test assemblies the architecture suite references, the laws
  kits among them.
  * docs: publish rungs are recorded in JSON metadata and drawn in Mermaid
  * feat(core): harden the state lock: cache saves take a writer slot, a probe refuses stores that ignore conditional writes (FT3040), the lease is a host setting
  * feat(cli): --lease sets a command's state lock lease
  * docs(examples): say how SpaceflightsStagingSchema runs without Docker
  * style(core): format strand D changes with CSharpier
  * chore(examples): starters and the repo ignore Flowthru's state and its lock files
  * docs(cli): say what the state lock file is and that it stays
  * feat(efcore): every EF Core item can be fingerprinted with one shared query
  * feat(efcore-npgsql): NpgsqlTable() can be fingerprinted
  * build: default Configuration before dist paths use it
  A build without -c wrote to dist/<project>/<tfm>/ while -c Debug wrote
  to dist/<project>/Debug/<tfm>/, so dotnet format loaded a stale
  CodeFixes DLL. Both now write Debug/.
  * feat(efcore): EF Core items can be .Transient(); the delete empties the table
  * test(efcore-npgsql): deletable laws for EF Core and Npgsql tables on PostgreSQL
  * test(efcore): run the provisioning laws against the EF Core document store
  On SQLite, and on PostgreSQL with the state table in a schema of its
  own, where the namespace laws apply.
  * feat(s3): objects derive a staging object under .staging/ and publish it in place by a server-side copy
  * test(analyzers): FT1419 reads a state catalog in another project from its attributes
  * docs(efcore): fingerprints on every EF Core item, transient tables, saves that carry their write mode
  * docs(adr): EF Core stores delete for .Transient(); a custom save carries its write mode
  * style(analyzers): format ReadOnlyItemOutputAnalyzer
  * style(core): format IFormatRowReader
  * chore(analyzers): register FT3040 in the release tracking table
  * docs: S3 derived staging, the state lock's conditional-write probe (FT3040), cache-save slot and configurable lease
  * style(core): csharpier
  * style(s3): csharpier
  * style(efcore-bulk): csharpier
  * style(efcore-npgsql): csharpier
  * style(efcore): csharpier
  * feat(core): type a format half's writability with IWritableFormat
  A binding can be written when its format half is an IWritableFormat and
  its medium half an IWritableMedium; a store fills both. Json, Text and
  Binary formats, and the directory store, are writable; staged-write and
  streaming-sink formats are writable by their interfaces. A catalog item
  whose binding's halves can't be written is read-only, so hermetic
  pre-flight refuses a step that writes it (FT3013), as does a directory of
  a read-only format. DeclaredCapabilitiesAttribute carries Unwritable for
  the analyzers.
  * feat(extensions): mark writable formats and stores; GQL mutation binding
  Csv, Parquet, Xml, Google Sheets and EF Core write; Excel, HTTP and GraphQL
  queries only read. GqlSingle(...).WithMutation(...) now returns
  GqlWritableSingleBinding, the only GraphQL binding a step may write.
  * feat(analyzers): FT1425 reports a step writing an item that can only be read
  A step output whose binding, in any environment, has a format half that
  isn't an IWritableFormat, a medium half that isn't an IWritableMedium, or a
  store that is neither, fails the build. Each Bind is judged with its own
  file's semantic model and matched to the step outputs at compilation end;
  helper-built declarations are followed, and a catalog in another project
  is judged from the generated attribute's Unwritable.
  * docs: helper-built declarations and typed writability
  FT1425 page; where the analyzers' reading of a declaration stops, on the
  diagnostics README and each affected page; FT3013 covers bindings whose
  halves only read; upgrade-guide entries; a dated amendment to core ADR
  0020.
  * style: format ticket 71 strand B files with CSharpier
  * fix(core): close the pre-merge review's runtime gaps
  - The staged-leftover sweep removes only staging written before every
    other live lock holder started, less a lease (now less a lease without
    a lock), so it never deletes another run's in-flight write.
    ISupportsStagedLeftoverCleanup.RemoveStagedLeftovers takes the cutoff.
  - A save renews the writer slot with the lease; AcquireAsync releases
    what it took when cancelled or failing part-way.
  - StateLocks.BreakAsync keeps live holders unless forced, and reports
    them in StateLockStatus.Refused.
  - Ctrl-C: discards and the check-state save run on their own bounded
    token, so a cancelled run discards its staging and records its marks.
  - A slice pattern, flows: label or flow label that matches nothing fails
    pre-flight with FT3016 (SliceMatchesNothing), suggesting the closest.
  - A second .Bind(...) throws, as a second .Staged(...) does.
  - ExecutionOptions' summaries, the issue URL, and --validation-depth in
    doc comments.
  * fix(cli): refuse flags and arguments that would change nothing
  - Each command accepts only its own flags (plus --env and --help); a flag
    another command takes is a usage error naming the flag and command.
  - --env with no catalog selecting an environment, and an unknown --flow,
    are usage errors (exit 2) instead of a no-op or a stack trace.
  - unlock --apply keeps live holders and says what each is doing, exiting
    1; --force removes them.
  - A cached step prints "(cached)".
  * feat(analyzers): report a declaration that binds twice (FT1426)
  FT1426 reads the declaration chain, into helpers, the way FT1417 does,
  and reports a .Bind(...) on a chain already bound. FT3016 (a slice that
  matches nothing) is registered, and FT1411's description names a
  neutral tag.
  * fix(aws-s3): pin a multipart copy to its source and keep its headers
  Every UploadPartCopy carries CopySourceIfMatch with the source's ETag,
  so a source replaced part-way fails the copy, and the multipart upload
  starts with the source's content headers, user metadata and SSE.
  * fix(xml): forward the staged-leftover cutoff
  * test(mermaid): declare the item-shape test's items through TestItems
  * docs(examples): name --validation-depth, not --depth
  * docs: record the pre-merge sweep's breaking changes and new codes
  FT1426 and FT3016 pages; the upgrade guide's breaking and changed
  behaviour; the slicing guide's --flow, --exclude and errors; clean
  --apply's DROP SCHEMA ... CASCADE and unlock --force in the CLI README;
  --validation-depth throughout.
  * refactor(core): name an item's use limits constraints, as the glossary does
  ItemConstraints already named the concept; the XML docs, the FT1416 title,
  the analyzers' identifiers and the DeclaredCapabilitiesAttribute property
  called it a restriction. The attribute's Restrictions property is now
  Constraints, and the generator writes it under that name.
  * test(efcore): name the anchor-constraining fixture parameter constrain
  * docs: call an item's use limits constraints in the glossary and docs
  * docs(adr): note that the glossary now calls restrictions constraints
  * build(deps): clear the NU1902/NU1903 vulnerable packages
  Pin the patched SQLitePCLRaw.bundle_e_sqlite3 (2.1.14),
  System.Security.Cryptography.Pkcs (9.0.23) and
  Microsoft.AspNetCore.WebUtilities (9.0.23) over the transitive copies
  EF Core Sqlite, EFCore.BulkExtensions and StrawberryShake bring, and
  move Testcontainers to 4.17.0, whose SSH.NET is 2026.0.0. The
  SpaceflightsEFCore template takes EF Core Sqlite 10.0.16, which carries
  the patched SQLite itself.
  * test: build Testcontainers containers with their image
  Testcontainers 4.17 obsoletes the parameterless builders; pass the
  image to the constructor instead.
  * chore(examples): build the staging schema's Postgres with its image
  Testcontainers 4.17 obsoletes the parameterless PostgreSqlBuilder.
  * refactor(efcore): read SQLite's busy code only from a SQLite context
  The document store's retry read SqliteErrorCode by name from any
  provider's DbException. It now reads it only when the context's provider
  is SQLite. DbException.ErrorCode can't replace the by-name read:
  Microsoft.Data.Sqlite leaves it E_FAIL and keeps SQLite's code in its
  own property. A test holds a write lock from another connection and
  asserts the save waits it out.
  * test(core): a project referencing the Flowthru package gets its analyzers
  Flowthru.Tests held only a csproj. Its one test packs the meta-package
  and the Flowthru packages it depends on from their build output into a
  scratch feed, under a version no other build uses, then builds a
  project outside the repository that references only Flowthru from that
  feed. A schema that isn't partial fails that build with FT1001, so the
  analyzers arrive through the packages and not the repository's build
  files. The Roslyn and test-helper references it never used are gone.
  * docs(adr): record that checks are tests and why runs continue past a failure
  The catalog-checks ADR gains a dated amendment: checks are tests kept
  in the code, run at build and run time and never switched off, after
  The Pragmatic Programmer (2nd ed.) Topic 25 and Topic 51, Tip 94, and a
  newly failing check marks an unmarked item as a newly failing test
  would. The failure-propagation ADR says why StopOnFirstError is off by
  default.
  * docs: show the rewrite for a write mode passed beside a bulk save
  The CS1503 from .WithSave(BulkSave.X(), mode) is a deliberate alpha
  break with no code fix; the upgrade guide now says so and shows the
  call before and after.
  * test(kits): name each laws subject; binding laws build the adapter; stronger medium laws
  LawsSubjectAttribute names the implementation a laws subclass runs. IBindingLaws
  builds the adapter, checks the writability markers against StorageTraits.CanWrite
  and round-trips a writable binding's SampleValues. IStorageMediumLaws adds
  truncation, empty payload, non-seekable input and missing-read-as-value laws.
  IFormatSerializerLaws also covers IFormatBase and IFormatRowReader, and
  IStagedBulkImportBindingLaws covers IStagedWrite.
  * test(arch): every implementation runs the kits of its surfaces
  LawsKitCoverageTests pairs each concrete runtime type with the kit surfaces it
  implements and fails a pair no LawsSubject-marked subclass in the mirror test
  project covers. The exemption list is empty; a stale entry fails.
  * test(core): name laws subjects; binding laws sample values
  * test(funit): run the kits of every FUnit implementation
  * test(aws.s3): run the kits of every AWS.S3 implementation
  * test(csv): run the kits of every Csv implementation
  * test(duckdb): run the kits of every DuckDB implementation
  * test(efcore.bulk): run the kits of every EFCore.Bulk implementation
  * test(efcore.npgsql): run the kits of every EFCore.Npgsql implementation
  * test(efcore): run the kits of every EFCore implementation
  * test(excel): run the kits of every Excel implementation
  * test(google.sheets): run the kits of every Google.Sheets implementation
  * test(gql): run the kits of every GQL implementation
  * test(http): run the kits of every Http implementation
  * test(metadata.diagnostics): run the kits of every Metadata.Diagnostics implementation
  * test(metadata.json): run the kits of every Metadata.Json implementation
  * test(metadata.mermaid): run the kits of every Metadata.Mermaid implementation
  * test(parquet): run the kits of every Parquet implementation
  * test(python): run the kits of every Python implementation
  * test(xml): run the kits of every Xml implementation
  * test(misc.dataframes): run the kits of every Misc.DataFrames implementation
  * docs: every implementation runs its kits, named with LawsSubject
  ADR 0037 records the gate, the binding laws that build the adapter and the
  stronger medium laws; ADR 0031's considered option points at it. The extension
  and test guides say implementations must subclass their kits, and the upgrade
  guide lists the kit changes.
  * feat(core): list each catalog item's effective binding, secrets redacted
  CatalogInspector lists every registered catalog, state catalogs included,
  with each item's type, effective binding in the selected environment (format,
  medium, resolved values and the configuration key behind each override,
  ignored configuration keys), constraints, opt-ins, staging item and doc-comment
  metadata. Values under secret-like keys, connection strings and URI
  credentials and queries are redacted in Core, so no consumer prints one.
  * feat(cli): catalog list shows the catalog; the matrix moves to catalog checks
  catalog list prints every registered catalog's items with their bindings in
  the environment and exits 1 when an item can't be bound. The check-timing
  matrix it used to print is catalog checks. catalog with any other subcommand
  is a usage error.
  * docs: catalog list lists the catalog, catalog checks prints the matrix
  Amend core ADR 0011 with the listing and its redaction rule, point the
  check-timing references at catalog checks, and record the breaking change in
  the upgrade guide.
  * feat(core): record the tables runs create, and clean only what Flowthru owns
  Provisioning now reports each table it created with the provider's identity
  for it, and Core records them as table ownership records (recorded metadata
  version 4, OwnedTables). clean drops owned tables explicitly, then each owned
  namespace once it is empty, never with what it holds; Flowthru's own state
  table goes last, and only once its records are settled. A version 3 document
  migrates by marking created namespaces TablesUnrecorded, so clean still
  claims the declared items' tables in them.
  * feat(cli): list each table and schema clean would drop
  * feat(efcore): own the tables provisioning creates on PostgreSQL and SQLite
  A PostgreSQL table is identified by its pg_class OID and a SQLite table by
  the SHA-256 of its definition. DropTable and DropNamespace recheck the
  identity in the dropping transaction and never cascade: a schema that still
  holds something is refused.
  * test(examples): clean drops the tables runs created in SpaceflightsStagingSchema
  * docs: clean drops the tables Flowthru created, then empty schemas, never CASCADE
  * test(efcore): read a staging item's invalid mark from InvalidItems, not the whole document
  * refactor(core)!: pass the run's state down and keep marks in a ledger of their own
  Replace the ambient check cache, check-run scope, lock session, observation
  log and staging redirect with one RunState, opened once for a run and for
  flowthru check, and a StepRun per step. Marks move out of CheckCache into a
  MarkLedger loaded from recorded metadata alone, so a lost cache manifest no
  longer loses them. Saves of state documents name their StateWriteLock; the
  lock's waits run on its clock. A failed Error resource check marks the items
  written through it. IInvalidItemRecorder is removed. Cleanup, observation and
  staged-session failures log through ILogger.
  * feat(generators)!: emit steps that load and save through their run
  * fix(cli): count a failed resource check in check's exit code, not as 255
  * refactor(extensions)!: run Python and DuckDB steps against their step run
  * test: run steps against explicit run state and move lock tests to a fake clock
  * docs: record explicit run state, the mark ledger and counted resource checks
  * style: format the run-state changes with CSharpier
  * feat(core): fail pre-flight on item labels two declarations share
  Every item property of each registered catalog is read, and a label
  more than one declaration names is a DuplicateLabel (FT3007) with scope
  "item", listing each Catalog.Property. An environment catalog counts its
  selected environment's declarations, and an alias is one declaration.
  * feat(core)!: run "should exist" by default and make CheckAt.Auto a flag
  Every item runs "should exist" without declaring it, so an input or a
  configuration section that is missing fails pre-flight. It resolves only
  where there is stored data to probe; .WithoutCheckExists() opts out, and
  an item with no .Bind carries no default. A configuration item whose
  section is missing now fails its load instead of binding new T(), and
  configuration items' built-ins run at Hermetic depth.
  CheckAt.Auto is now 1 << 6 and means the derived timings everywhere,
  never OnDemand, so Auto | OnDemand adds on-demand. Observations and the
  read-side built-ins on written items no longer run on demand under Auto.
  A grouped check meets its group by intersection; when only one side
  holds Auto and the other names a timing outside it, the declaration
  throws. CheckTimings.None replaces Auto as the empty set.
  BREAKING CHANGE: CheckAt.Auto is no longer 0; ResolvedTimings.Unhonored
  and BuiltinChecks.Possible report CheckTimings.None for nothing.
  * fix(cli): say to add OnDemand beside Auto when no check runs on demand
  * feat(analyzers): report a redundant .CheckExists() (FT1427) and a restated Auto set (FT1428)
  The timing analyzers read CheckAt.Auto as the flag it now is. FT1409
  also reports a grouped check whose at: and its group's meet only
  depending on the item's role (one side holds Auto, the other names a
  timing outside it). FT1427 warns about a .CheckExists() at Auto, which
  every item runs already. FT1428 suggests CheckAt.Auto for an explicit
  set on a .ReadOnly() item that spells out what Auto derives there.
  * feat(analyzers): remove a redundant .CheckExists() and write restated timings as Auto
  Ft1427RemoveCheckExistsFix removes the call with its line, keeping a
  comment above it. CheckTimingNarrowFix fixes FT1428 by writing Auto
  beside the timings it doesn't derive, and the narrowing fixes keep the
  Auto flag when they rewrite an at:.
  * test(core): default "should exist", additive Auto, missing configuration and duplicate item labels
  * test(analyzers): FT1427, FT1428 and FT1409's role-dependent groups, with Auto as a flag
  * test(cli): ask for on-demand observations with Auto | OnDemand
  * test(funit): drop restated .CheckExists() and opt the bare item out of the default
  * test(efcore): drop a .CheckExists() the default runs
  * refactor(examples): drop the .CheckExists() calls every item now runs by default
  Applied with dotnet format analyzers --diagnostics FT1427.
  * fix(examples): ask for Auto plus OnDemand where SpaceflightsFUnit meant both
  Auto | OnDemand used to mean only OnDemand, so the raw companies group
  spelled the derived timings out by hand. With Auto a flag, it and the
  observations and the intermediate row check that should keep running in
  flowthru check say Auto | OnDemand.
  * docs(adr): "should exist" is on by default, and CheckAt.Auto is a flag that combines
  * docs(diagnostics): FT1427, FT1428 and FT3007 pages; FT1409 covers role-dependent groups
  * docs(examples): examples rely on the default "should exist" and write Auto | OnDemand
  * docs: the default "should exist", additive Auto and duplicate item labels, with their breaking changes
  * style: format ticket 74 files with CSharpier
  * test(core): drive the fake clock through lock releases and contended waits
  A release or acquire that collides with a renewal pauses on the lock's
  clock before retrying; on a fake clock that pause never ends unless the
  test moves time on.
  * fix(core): a directory save refuses keys its load can't read back
  A DirectoryStorageAdapter save wrote entries Load never reads: keys in a
  subdirectory (Load reads the top level only) and names outside the file
  pattern. Such a save now fails before writing anything, naming the key
  and why. The save-safety tests that pinned subdirectory writes now pin
  the refusal.
  * fix(efcore): the document store refuses bytes it can't keep as text
  EFCoreDocumentStore keeps a document as UTF-8 text, so a binary payload
  came back mangled or empty, and a leading byte-order mark was dropped. A
  write whose bytes aren't valid UTF-8, or contain NUL, now fails before
  anything is stored, naming the document; text, a byte-order mark
  included, reads back byte for byte.
  * test(kits): a medium keeps binary bytes or refuses them as a value
  IStorageMediumLaws states its payload contract: every writable medium
  keeps NUL-free UTF-8 text, and may refuse other bytes only as a failed
  write that leaves what it held. A new law writes every byte value and
  checks the medium either reads them back exactly or refused them.
  * docs: directory saves and EF Core documents refuse what they can't keep
  * feat(core): local bindings name their root
  A local binding names the directory it sits under, as an S3 binding names
  its bucket: b.Csv().OnLocal(Roots.Data).At("_01_Raw/companies.csv").
  The host binds each root (flowthru.BindRoot(root, directory)) and
  configuration can set or move it under Flowthru:Roots:<Name>. A root a
  binding names that nothing binds fails pre-flight (FT3019), naming every
  item on it. AtPath keeps only absolute paths; a relative one fails when the
  item binds.
  UseDataRoot, its DataRoot singleton and BindingContext's dataRoot are
  removed. BindingContext.WithRoot binds a root for a hand-built catalog, and
  BindingContext.ResolvePath(root, path) resolves a local path from the
  binding's own root. The local medium's configurable keys are Root and Path.
  catalog list shows each root's name and resolved directory. The state
  stores keep their .flowthru/ defaults, now on an internal working-directory
  root.
  * feat(analyzers): FT1421 relative AtPath and FT1422 removed data root
  FT1421 reports .AtPath with a relative path the compiler can read, on a
  file format or a directory binding. FT1422 reports the removed data root:
  UseDataRoot(…) on a Flowthru builder and dataRoot: on new BindingContext(…).
  One code fix rewrites all three onto LocalRoot.Data (OnLocal(…).At(…),
  BindRoot(LocalRoot.Data, …), .WithRoot(LocalRoot.Data, …)) and adds the
  using, so dotnet format analyzers --diagnostics FT1421 FT1422 migrates a
  solution. [JsonItem] generates OnLocal(LocalRoot.Data) for a relative path.
  * feat(cli): catalog list shows a local binding's root and directory
  * docs(extensions): bind local examples on a root
  * feat(core): an override that reaches nothing fails pre-flight (FT3017)
  Bindings declare the configuration keys they read (IBinding<T>.AcceptedKeys,
  abstract on Medium, FileFormat and StoreBinding). Pre-flight fails a
  Flowthru:Catalog section whose label names no item, or a key the item's
  binding in the selected environment doesn't read. The catalog listing
  judges ignored keys by the same rule, and the duplicate-label check and
  this one share one enumeration of the registered catalogs' items.
  * feat(cli): catalog list marks keys and labels that reach nothing
  * feat(extensions): stock bindings declare the configuration keys they read
  * test(kits): IBindingLaws checks every key WithValues reads is accepted
  * test(core): overrides that reach nothing, and test bindings declare their keys
  * test(extensions): S3 Path and CSV NullValues overrides, EF Core document binding laws
  * docs: FT3017, the accepted-keys obligation, and the upgrade notes
  * fix(core): a binding's root survives a round trip through its values
  The working-directory root behind the state store defaults has a reserved
  name, which LocalRoot.Named rejects. Reading a Root value back now accepts
  it, so WithValues keeps the defaults on their root.
  * fix(analyzers): FT1421 reads an interpolated path's relative start
  $"_03_Primary/{name}.parquet" is relative whatever fills the hole, so FT1421
  reports it and its code fix moves it onto LocalRoot.Data.
  * fix(cli): catalog list shows a binding's root before its path
  Root comes first in a local binding's values, so the documented sample
  matches the output. Tests cover a root configuration moved.
  * test(core): bind roots in tests, and cover roots end to end
  Catalogs built in tests bind LocalRoot.Data (TestItems binds it by default).
  Data-root tests become root tests: two roots resolve apart, configuration
  moves a root, an unbound root fails pre-flight once with its items, and
  binding a root twice to different directories throws. The FT1421/FT1422
  code fixes migrated the remaining declarations.
  * test(extensions): move relative AtPath declarations onto LocalRoot.Data
  Applied with dotnet format analyzers --diagnostics FT1421 FT1422.
  * refactor(examples): local items name their root and hosts bind it
  dotnet format analyzers --diagnostics FT1421 FT1422 moved every relative
  AtPath onto LocalRoot.Data and UseDataRoot to BindRoot. The
  SpaceflightsDistributed host, which has no analyzer reference, and the
  comments that described the data root were edited by hand.
  * docs(core): amend ADR 0011 for named roots, and document FT1421, FT1422, FT3019
  * docs: local bindings name their root in guides, skills and the glossary
  Adds Root to the examples glossary and the breaking changes to the upgrade
  guide. Every relative AtPath sample now names LocalRoot.Data, and hosts
  call BindRoot.
  * test(extensions): binding values carry the item's root
  * test(core): name tests for roots, not the data root
  * style: format the root changes with CSharpier
  * docs: sync snippets with the formatted examples
  * feat(core): pre-flight fails a configured root nothing uses (FT3018)
  FT3017 judges Flowthru:Catalog only. A Flowthru:Roots:<Name> that no
  BindRoot, item or state store uses moves nothing, so pre-flight reports it
  with the roots in use and the closest name. A declaration keeps its binding
  failure, so an item on an unbound root still counts its root as in use.
  * test(core): a mistyped Flowthru:Roots name fails pre-flight with a suggestion
  * docs: document FT3018
  * fix(examples): WideTransformBenchmark's sized shards sit on LocalRoot.Data
  Their paths are built at run time, so FT1421 couldn't see them and the
  run failed when the items bound. Program comments that still described
  relative AtPath values now name the root.
  * docs: sync snippets with the example comments
  * docs(examples): FailsToLoad is only for items that opted out of "should exist

### ❤️ Thank You

- Spencer Elkington

## 0.30.0 (2026-07-20)

### 🚀 Features

- SpaceflightsDuckDB starter example ([#146](https://github.com/chaoticgoodcomputing/flowthru/pull/146))
- wide-transform benchmark example with self-ingested profiling ([#147](https://github.com/chaoticgoodcomputing/flowthru/pull/147))

### 🩹 Fixes

- DuckDB and server-to-server architecture ([#145](https://github.com/chaoticgoodcomputing/flowthru/pull/145), [#133](https://github.com/chaoticgoodcomputing/flowthru/issues/133), [#135](https://github.com/chaoticgoodcomputing/flowthru/issues/135), [#136](https://github.com/chaoticgoodcomputing/flowthru/issues/136), [#137](https://github.com/chaoticgoodcomputing/flowthru/issues/137), [#138](https://github.com/chaoticgoodcomputing/flowthru/issues/138), [#134](https://github.com/chaoticgoodcomputing/flowthru/issues/134), [#139](https://github.com/chaoticgoodcomputing/flowthru/issues/139), [#129](https://github.com/chaoticgoodcomputing/flowthru/issues/129), [#126](https://github.com/chaoticgoodcomputing/flowthru/issues/126), [#127](https://github.com/chaoticgoodcomputing/flowthru/issues/127))
- secure mechanism for cross-extension handling in cases where extensions can natively use each others credentials. ([853fb12c](https://github.com/chaoticgoodcomputing/flowthru/commit/853fb12c))
- error registration ([c40014f7](https://github.com/chaoticgoodcomputing/flowthru/commit/c40014f7))

### ❤️ Thank You

- Spencer Elkington

## 0.29.0 (2026-07-10)

### 🚀 Features

- SpaceflightsDuckDB starter example ([#146](https://github.com/chaoticgoodcomputing/flowthru/pull/146))
- wide-transform benchmark example with self-ingested profiling ([#147](https://github.com/chaoticgoodcomputing/flowthru/pull/147))

### ❤️ Thank You

- Spencer Elkington

## 0.28.1 (2026-07-09)

### 🩹 Fixes

- DuckDB and server-to-server architecture ([#145](https://github.com/chaoticgoodcomputing/flowthru/pull/145), [#133](https://github.com/chaoticgoodcomputing/flowthru/issues/133), [#135](https://github.com/chaoticgoodcomputing/flowthru/issues/135), [#136](https://github.com/chaoticgoodcomputing/flowthru/issues/136), [#137](https://github.com/chaoticgoodcomputing/flowthru/issues/137), [#138](https://github.com/chaoticgoodcomputing/flowthru/issues/138), [#134](https://github.com/chaoticgoodcomputing/flowthru/issues/134), [#139](https://github.com/chaoticgoodcomputing/flowthru/issues/139), [#129](https://github.com/chaoticgoodcomputing/flowthru/issues/129), [#126](https://github.com/chaoticgoodcomputing/flowthru/issues/126), [#127](https://github.com/chaoticgoodcomputing/flowthru/issues/127))

### ❤️ Thank You

- Spencer Elkington

## 0.28.0 (2026-07-07)

### 🚀 Features

- FlowSource for streaming-native architecture ([#125](https://github.com/chaoticgoodcomputing/flowthru/pull/125), [#113](https://github.com/chaoticgoodcomputing/flowthru/issues/113), [#115](https://github.com/chaoticgoodcomputing/flowthru/issues/115), [#114](https://github.com/chaoticgoodcomputing/flowthru/issues/114), [#116](https://github.com/chaoticgoodcomputing/flowthru/issues/116), [#122](https://github.com/chaoticgoodcomputing/flowthru/issues/122), [#120](https://github.com/chaoticgoodcomputing/flowthru/issues/120), [#121](https://github.com/chaoticgoodcomputing/flowthru/issues/121), [#117](https://github.com/chaoticgoodcomputing/flowthru/issues/117), [#119](https://github.com/chaoticgoodcomputing/flowthru/issues/119), [#118](https://github.com/chaoticgoodcomputing/flowthru/issues/118), [#123](https://github.com/chaoticgoodcomputing/flowthru/issues/123), [#124](https://github.com/chaoticgoodcomputing/flowthru/issues/124), [#112](https://github.com/chaoticgoodcomputing/flowthru/issues/112), [#111](https://github.com/chaoticgoodcomputing/flowthru/issues/111))

### ❤️ Thank You

- Spencer Elkington

## 0.27.1 (2026-07-02)

### 🩹 Fixes

- resolution of S3+Parquet combo errors in Fargate ([3623f784](https://github.com/chaoticgoodcomputing/flowthru/commit/3623f784))

### ❤️ Thank You

- Spencer Elkington

## 0.27.0 (2026-07-01)

### 🚀 Features

- get nuget publishing back on track ([b66b5ef1](https://github.com/chaoticgoodcomputing/flowthru/commit/b66b5ef1))

### ❤️ Thank You

- Spencer Elkington

## 0.26.1 (2026-07-01)

### 🩹 Fixes

- release guard ([281fbc5d](https://github.com/chaoticgoodcomputing/flowthru/commit/281fbc5d))

### ❤️ Thank You

- Spencer Elkington

## 0.26.0 (2026-06-17)

### 🚀 Features

- restore improved concurrency ([8484f2e3](https://github.com/chaoticgoodcomputing/flowthru/commit/8484f2e3))

### 🩹 Fixes

- ci nuget publishing ([#109](https://github.com/chaoticgoodcomputing/flowthru/pull/109))

### ❤️ Thank You

- Spencer Elkington

## 0.25.0 (2026-06-02)

### 🚀 Features

- restore ability to configure pre-flight depth on invocation ([1a56279f](https://github.com/chaoticgoodcomputing/flowthru/commit/1a56279f))

### 🩹 Fixes

- update analyzer releases ([d10219c2](https://github.com/chaoticgoodcomputing/flowthru/commit/d10219c2))
- separate build and test in CI ([0dc50622](https://github.com/chaoticgoodcomputing/flowthru/commit/0dc50622))

### ❤️ Thank You

- Spencer Elkington

## 0.24.0 (2026-06-02)

### 🚀 Features

- python optimizations for custom launchers & bulk marshalling ([#68](https://github.com/chaoticgoodcomputing/flowthru/pull/68))
- google sheets extension ([#97](https://github.com/chaoticgoodcomputing/flowthru/pull/97))
- aws s3 storage medium ([#69](https://github.com/chaoticgoodcomputing/flowthru/pull/69), [#99](https://github.com/chaoticgoodcomputing/flowthru/pull/99), [#70](https://github.com/chaoticgoodcomputing/flowthru/issues/70), [#71](https://github.com/chaoticgoodcomputing/flowthru/issues/71), [#73](https://github.com/chaoticgoodcomputing/flowthru/issues/73))

### 🩹 Fixes

- restore service config for threading ([51751d8d](https://github.com/chaoticgoodcomputing/flowthru/commit/51751d8d))
- resolve logging race condition on multiworker python ([125e11cc](https://github.com/chaoticgoodcomputing/flowthru/commit/125e11cc))
- trigger S3 build ([e935393c](https://github.com/chaoticgoodcomputing/flowthru/commit/e935393c))

### ❤️ Thank You

- Spencer Elkington

## 0.23.0 (2026-05-30)

### 🚀 Features

- google sheets extension ([#97](https://github.com/chaoticgoodcomputing/flowthru/pull/97))

### ❤️ Thank You

- Spencer Elkington

## 0.22.0 (2026-05-27)

### 🚀 Features

- python optimizations for custom launchers & bulk marshalling ([#68](https://github.com/chaoticgoodcomputing/flowthru/pull/68))

### ❤️ Thank You

- Spencer Elkington

## 0.21.0 (2026-05-24)

### 🚀 Features

- **caching:** ServiceRef.ObservationOnly variant so ILogger doesn't uncacheable steps ([fcabff38](https://github.com/chaoticgoodcomputing/flowthru/commit/fcabff38))

### ❤️ Thank You

- Spencer Elkington

## 0.20.0 (2026-05-23)

### 🚀 Features

- mermaid split-diagrams for >3 flows in a DAG ([f8336ba5](https://github.com/chaoticgoodcomputing/flowthru/commit/f8336ba5))

### ❤️ Thank You

- Spencer Elkington

## 0.19.0 (2026-05-23)

### 🚀 Features

- **core:** share a single ILogger between the engine and steps ([26754906](https://github.com/chaoticgoodcomputing/flowthru/commit/26754906))
- **examples:** wire ILogger through Iris and Spaceflights ([450837cb](https://github.com/chaoticgoodcomputing/flowthru/commit/450837cb))
- **examples:** wire ILogger through SimpleEffectsExample ([9c80f9fc](https://github.com/chaoticgoodcomputing/flowthru/commit/9c80f9fc))
- **python:** bridge Python stderr into engine's shared ILogger ([7496e075](https://github.com/chaoticgoodcomputing/flowthru/commit/7496e075))

### 🩹 Fixes

- **logging:** post-audit cleanup against CONTRIBUTING conventions ([83cf9a10](https://github.com/chaoticgoodcomputing/flowthru/commit/83cf9a10))

### ❤️ Thank You

- Spencer Elkington

## 0.18.5 (2026-05-22)

### 🩹 Fixes

- mermaid and metadata fixes ([#32](https://github.com/chaoticgoodcomputing/flowthru/pull/32))

### ❤️ Thank You

- Spencer Elkington

## 0.18.4 (2026-05-22)

### 🩹 Fixes

- fix package prop files on examples ([be6b18f0](https://github.com/chaoticgoodcomputing/flowthru/commit/be6b18f0))

### ❤️ Thank You

- Spencer Elkington

## 0.18.3 (2026-05-19)

### 🩹 Fixes

- resolve caching issues around Python and warnings for un-roundtrippable typings ([7943eb09](https://github.com/chaoticgoodcomputing/flowthru/commit/7943eb09))

### ❤️ Thank You

- Spencer Elkington

## 0.18.2 (2026-05-18)

### 🩹 Fixes

- added python step cacheability ([9de83fed](https://github.com/chaoticgoodcomputing/flowthru/commit/9de83fed))

### ❤️ Thank You

- Spencer Elkington

## 0.18.1 (2026-05-14)

### 🩹 Fixes

- added cache hits/misses to metadata ([ee430800](https://github.com/chaoticgoodcomputing/flowthru/commit/ee430800))

### ❤️ Thank You

- Spencer Elkington

## 0.18.0 (2026-05-14)

### 🚀 Features

- caching mechanisms for steps and inputs. ([#21](https://github.com/chaoticgoodcomputing/flowthru/pull/21))

### ❤️ Thank You

- Spencer Elkington

## 0.17.5 (2026-05-13)

### 🩹 Fixes

- resolve template issues, re-add template testing. ([a1e798fd](https://github.com/chaoticgoodcomputing/flowthru/commit/a1e798fd))
- better Python marshalling + debugging support ([5d9d4f13](https://github.com/chaoticgoodcomputing/flowthru/commit/5d9d4f13))
- stronger arrow marshalling round-trip from Python ([32aa8d77](https://github.com/chaoticgoodcomputing/flowthru/commit/32aa8d77))
- resolve python node flow metadata issues ([eb363ced](https://github.com/chaoticgoodcomputing/flowthru/commit/eb363ced))

### ❤️ Thank You

- Spencer Elkington

## 0.17.4 (2026-05-13)

### 🩹 Fixes

- resolve NuGet pack issues ([1d9ed487](https://github.com/chaoticgoodcomputing/flowthru/commit/1d9ed487))

### ❤️ Thank You

- Spencer Elkington

## 0.17.3 (2026-05-13)

### 🩹 Fixes

- correct funit ID for NuGet ([4555bdc3](https://github.com/chaoticgoodcomputing/flowthru/commit/4555bdc3))

### ❤️ Thank You

- Spencer Elkington

## 0.17.2 (2026-05-12)

### 🩹 Fixes

- updated FlowthruCoverage advanced example for adjustment to funit reorg ([f1c7b3e8](https://github.com/chaoticgoodcomputing/flowthru/commit/f1c7b3e8))

### ❤️ Thank You

- Spencer Elkington

## 0.17.1 (2026-05-11)

### 🩹 Fixes

- restore topology for funit packages ([6069dde3](https://github.com/chaoticgoodcomputing/flowthru/commit/6069dde3))

### ❤️ Thank You

- Spencer Elkington

## 0.17.0 (2026-05-11)

### 🚀 Features

- functional programming core overhaul ([#20](https://github.com/chaoticgoodcomputing/flowthru/pull/20), [#1](https://github.com/chaoticgoodcomputing/flowthru/issues/1), [#15](https://github.com/chaoticgoodcomputing/flowthru/issues/15), [#10](https://github.com/chaoticgoodcomputing/flowthru/issues/10), [#13](https://github.com/chaoticgoodcomputing/flowthru/issues/13), [#7](https://github.com/chaoticgoodcomputing/flowthru/issues/7), [#3](https://github.com/chaoticgoodcomputing/flowthru/issues/3), [#4](https://github.com/chaoticgoodcomputing/flowthru/issues/4), [#9](https://github.com/chaoticgoodcomputing/flowthru/issues/9), [#14](https://github.com/chaoticgoodcomputing/flowthru/issues/14), [#11](https://github.com/chaoticgoodcomputing/flowthru/issues/11), [#12](https://github.com/chaoticgoodcomputing/flowthru/issues/12), [#5](https://github.com/chaoticgoodcomputing/flowthru/issues/5), [#6](https://github.com/chaoticgoodcomputing/flowthru/issues/6), [#2](https://github.com/chaoticgoodcomputing/flowthru/issues/2), [#8](https://github.com/chaoticgoodcomputing/flowthru/issues/8), [#16](https://github.com/chaoticgoodcomputing/flowthru/issues/16), [#18](https://github.com/chaoticgoodcomputing/flowthru/issues/18))

### ❤️ Thank You

- Spencer Elkington

## 0.16.1 (2026-05-06)

### 🩹 Fixes

- remove initial fp stab ([e480f118](https://github.com/chaoticgoodcomputing/flowthru/commit/e480f118))

### ❤️ Thank You

- Spencer Elkington

## 0.16.0 (2026-05-05)

### 🚀 Features

- flowthru catalog lifecycle hooks ([70126aff](https://github.com/chaoticgoodcomputing/flowthru/commit/70126aff))
- further efcore production examples and infrastructure ([9d0614a9](https://github.com/chaoticgoodcomputing/flowthru/commit/9d0614a9))

### ❤️ Thank You

- Spencer Elkington

## 0.15.0 (2026-05-03)

### 🚀 Features

- finish data compat testing layer and refactors ([f2e3b2c7](https://github.com/chaoticgoodcomputing/flowthru/commit/f2e3b2c7))
- wrap up data feature matrix & optimize example runs ([e7e6b9c3](https://github.com/chaoticgoodcomputing/flowthru/commit/e7e6b9c3))

### 🩹 Fixes

- phase 1 of diagnostic setup ([1b27a9f7](https://github.com/chaoticgoodcomputing/flowthru/commit/1b27a9f7))
- set up second phase on data extension surface ([f9dc25a5](https://github.com/chaoticgoodcomputing/flowthru/commit/f9dc25a5))
- add metatest compat matrix for storage extensions ([f1a4a99f](https://github.com/chaoticgoodcomputing/flowthru/commit/f1a4a99f))
- resolve scratch doc reference ([c5c48456](https://github.com/chaoticgoodcomputing/flowthru/commit/c5c48456))

### ❤️ Thank You

- Spencer Elkington

## 0.14.1 (2026-05-03)

### 🩹 Fixes

- phase 1 of diagnostic setup ([1b27a9f7](https://github.com/chaoticgoodcomputing/flowthru/commit/1b27a9f7))
- set up second phase on data extension surface ([f9dc25a5](https://github.com/chaoticgoodcomputing/flowthru/commit/f9dc25a5))

### ❤️ Thank You

- Spencer Elkington

## 0.14.0 (2026-05-01)

### 🚀 Features

- stronger opt-in post-run metadata options ([550193ae](https://github.com/chaoticgoodcomputing/flowthru/commit/550193ae))

### ❤️ Thank You

- Spencer Elkington

## 0.13.0 (2026-04-30)

### 🚀 Features

- complete service DI system for steps ([69bd4e1c](https://github.com/chaoticgoodcomputing/flowthru/commit/69bd4e1c))
- step example project ([aa750404](https://github.com/chaoticgoodcomputing/flowthru/commit/aa750404))

### 🩹 Fixes

- set up zero-arity steps ([83f16fb4](https://github.com/chaoticgoodcomputing/flowthru/commit/83f16fb4))
- consistent pattern for file directory loading ([bcd1d032](https://github.com/chaoticgoodcomputing/flowthru/commit/bcd1d032))

### ❤️ Thank You

- Spencer Elkington

## 0.12.3 (2026-04-30)

### 🩹 Fixes

- leverage EFCore builtin utilities for runtime shape validationa across frameworks ([6ea0f606](https://github.com/chaoticgoodcomputing/flowthru/commit/6ea0f606))
- miscellaneous fixes from additional extension testing coverage ([7db5c7dc](https://github.com/chaoticgoodcomputing/flowthru/commit/7db5c7dc))

### ❤️ Thank You

- Spencer Elkington

## 0.12.2 (2026-04-29)

### 🩹 Fixes

- test fixtures & CSV nullability fix ([80a6a4f6](https://github.com/chaoticgoodcomputing/flowthru/commit/80a6a4f6))
- resolved nullability bug for PGSQL on EFCore shape validator ([0cb460d9](https://github.com/chaoticgoodcomputing/flowthru/commit/0cb460d9))

### ❤️ Thank You

- Spencer Elkington

## 0.12.1 (2026-04-29)

### 🩹 Fixes

- efcore forward look at query shapes ([f531dede](https://github.com/chaoticgoodcomputing/flowthru/commit/f531dede))

### ❤️ Thank You

- Spencer Elkington

## 0.12.0 (2026-04-28)

### 🚀 Features

- xml extension ([f056ef74](https://github.com/chaoticgoodcomputing/flowthru/commit/f056ef74))
- better local coverage analytics ([a4b8fa29](https://github.com/chaoticgoodcomputing/flowthru/commit/a4b8fa29))

### 🩹 Fixes

- remove funit discovery from examples project ([11b41d80](https://github.com/chaoticgoodcomputing/flowthru/commit/11b41d80))
- code coverage for examples ([27f468b4](https://github.com/chaoticgoodcomputing/flowthru/commit/27f468b4))
- resolve test output cache issue ([c8d6a965](https://github.com/chaoticgoodcomputing/flowthru/commit/c8d6a965))
- better coverage analytics ([5858b558](https://github.com/chaoticgoodcomputing/flowthru/commit/5858b558))
- less flakey template testing ([f94a8de7](https://github.com/chaoticgoodcomputing/flowthru/commit/f94a8de7))
- updated inputs for coverage ([d0646912](https://github.com/chaoticgoodcomputing/flowthru/commit/d0646912))
- unignore missing coverage analysis flow ([d9f2d7cb](https://github.com/chaoticgoodcomputing/flowthru/commit/d9f2d7cb))

### ❤️ Thank You

- Spencer Elkington

## 0.11.0 (2026-04-24)

### 🚀 Features

- destination-based inspection during pre-flight ([2dfb6682](https://github.com/chaoticgoodcomputing/flowthru/commit/2dfb6682))

### 🩹 Fixes

- resolved covlet blobstring ([b3240dec](https://github.com/chaoticgoodcomputing/flowthru/commit/b3240dec))

### ❤️ Thank You

- Spencer Elkington

## 0.10.1 (2026-04-24)

### 🩹 Fixes

- better codecov analytics ([bf83f280](https://github.com/chaoticgoodcomputing/flowthru/commit/bf83f280))
- clean up coverlet run settings ([77e3da4e](https://github.com/chaoticgoodcomputing/flowthru/commit/77e3da4e))
- reorder codecov to end of release flow ([acee860c](https://github.com/chaoticgoodcomputing/flowthru/commit/acee860c))
- split codecov yaml and upload in release flow ([759ab6b8](https://github.com/chaoticgoodcomputing/flowthru/commit/759ab6b8))

### ❤️ Thank You

- Spencer Elkington

## 0.10.0 (2026-04-24)

### 🚀 Features

- EFCore bulk extension ([64dacb27](https://github.com/chaoticgoodcomputing/flowthru/commit/64dacb27))

### 🩹 Fixes

- relative paths within CS project files ([0883bb27](https://github.com/chaoticgoodcomputing/flowthru/commit/0883bb27))
- resolve slnx issue ([5dbae0d9](https://github.com/chaoticgoodcomputing/flowthru/commit/5dbae0d9))

### ❤️ Thank You

- Spencer Elkington

## 0.9.0 (2026-04-23)

### 🚀 Features

- runtime exception reporting addition ([6a4f30db](https://github.com/chaoticgoodcomputing/flowthru/commit/6a4f30db))

### 🩹 Fixes

- performance resolution for shallow inspection across extensions ([78e4c3a1](https://github.com/chaoticgoodcomputing/flowthru/commit/78e4c3a1))
- performance improvements on parquet IO ([8aa35955](https://github.com/chaoticgoodcomputing/flowthru/commit/8aa35955))
- resolve flow config issues ([e20a9144](https://github.com/chaoticgoodcomputing/flowthru/commit/e20a9144))
- temp remove spark compat pending databricks branch integration ([65b1aee3](https://github.com/chaoticgoodcomputing/flowthru/commit/65b1aee3))
- resolve SpaceflightsEnhanced config settings ([a654c16e](https://github.com/chaoticgoodcomputing/flowthru/commit/a654c16e))
- resolve brittle template test pack dependency ([c0038c9d](https://github.com/chaoticgoodcomputing/flowthru/commit/c0038c9d))

### ❤️ Thank You

- Spencer Elkington

## 0.8.0 (2026-04-23)

### 🚀 Features

- pull over HTTP, storage cache ([8d430203](https://github.com/chaoticgoodcomputing/flowthru/commit/8d430203))
- better metadata surface and default provider behavior ([d9df524f](https://github.com/chaoticgoodcomputing/flowthru/commit/d9df524f))
- migrate to dotnet IConfiguration ([d3c8e50d](https://github.com/chaoticgoodcomputing/flowthru/commit/d3c8e50d))
- extensions now use idiomatic C# config system ([77100c0c](https://github.com/chaoticgoodcomputing/flowthru/commit/77100c0c))
- configuration as catalog ([ed8e3cb4](https://github.com/chaoticgoodcomputing/flowthru/commit/ed8e3cb4))

### 🩹 Fixes

- resolve issue with GitHub pre-releases ([95b15373](https://github.com/chaoticgoodcomputing/flowthru/commit/95b15373))
- resolve CI orphaned head issue ([ec5c7237](https://github.com/chaoticgoodcomputing/flowthru/commit/ec5c7237))
- resolve issues with manual dispatch deployments hitting NX versioning clothesline. ([07c1da41](https://github.com/chaoticgoodcomputing/flowthru/commit/07c1da41))

### ❤️ Thank You

- Spencer Elkington

## 0.7.0 (2026-04-17)

### 🚀 Features

- pull over HTTP, storage cache ([8d430203](https://github.com/chaoticgoodcomputing/flowthru/commit/8d430203))

### 🩹 Fixes

- increase performance of shallow inspection on GQL+EFCore ([11e848a5](https://github.com/chaoticgoodcomputing/flowthru/commit/11e848a5))
- richer metadata on flow exports ([3a8c7de4](https://github.com/chaoticgoodcomputing/flowthru/commit/3a8c7de4))

### ❤️ Thank You

- Spencer Elkington

## 0.6.2 (2026-04-17)

### 🩹 Fixes

- increase performance of shallow inspection on GQL+EFCore ([11e848a5](https://github.com/chaoticgoodcomputing/flowthru/commit/11e848a5))
- richer metadata on flow exports ([3a8c7de4](https://github.com/chaoticgoodcomputing/flowthru/commit/3a8c7de4))

### ❤️ Thank You

- Spencer Elkington

## 0.6.1 (2026-04-16)

### 🩹 Fixes

- increase performance of shallow inspection on GQL+EFCore ([11e848a5](https://github.com/chaoticgoodcomputing/flowthru/commit/11e848a5))

### ❤️ Thank You

- Spencer Elkington

## 0.6.0 (2026-04-16)

### 🚀 Features

- step-based parameterized catalog entries in GQL ([5639dda9](https://github.com/chaoticgoodcomputing/flowthru/commit/5639dda9))
- gql query object for better control over materializing data ([c993ab35](https://github.com/chaoticgoodcomputing/flowthru/commit/c993ab35))
- better deferred loading on EFCore ([f0657a0a](https://github.com/chaoticgoodcomputing/flowthru/commit/f0657a0a))

### 🩹 Fixes

- make spark example spark-ier ([6c15703b](https://github.com/chaoticgoodcomputing/flowthru/commit/6c15703b))
- actual funit tests added to spaceflights distributed ([62e51a30](https://github.com/chaoticgoodcomputing/flowthru/commit/62e51a30))
- actual reformat ([3896a28a](https://github.com/chaoticgoodcomputing/flowthru/commit/3896a28a))

### ⏪ Revert

- remove step-based parameterized GQL catalog entries ([132eadf9](https://github.com/chaoticgoodcomputing/flowthru/commit/132eadf9))

### ❤️ Thank You

- Spencer Elkington

## 0.5.1 (2026-04-15)

### 🚀 Features

- parallelized pre-flight checks ([90dba94](https://github.com/chaoticgoodcomputing/flowthru/commit/90dba94))
- scheduling strategy system ([42040ef](https://github.com/chaoticgoodcomputing/flowthru/commit/42040ef))
- post-run metadata provider ([a2efd01](https://github.com/chaoticgoodcomputing/flowthru/commit/a2efd01))
- starter on dropped neural net example, fix for enums in arrow ([125d8d6](https://github.com/chaoticgoodcomputing/flowthru/commit/125d8d6))
- spark extension ([#4](https://github.com/chaoticgoodcomputing/flowthru/pull/4))
- funit test aggregation for distributed projects ([066e12b](https://github.com/chaoticgoodcomputing/flowthru/commit/066e12b))

### 🩹 Fixes

- include unreleased conventional commits on new releases ([f92f512](https://github.com/chaoticgoodcomputing/flowthru/commit/f92f512))
- further CI/CD enhancements for nuget flow ([cf0bb18](https://github.com/chaoticgoodcomputing/flowthru/commit/cf0bb18))
- prerelease pack issues resolved ([7825d13](https://github.com/chaoticgoodcomputing/flowthru/commit/7825d13))
- testing for parallelized pre-flight checks ([ee7d58c](https://github.com/chaoticgoodcomputing/flowthru/commit/ee7d58c))
- resolve enum issues with arrow marshalling ([b9d2677](https://github.com/chaoticgoodcomputing/flowthru/commit/b9d2677))
- attempt hungarian solver on dropped neural ([bfa64e0](https://github.com/chaoticgoodcomputing/flowthru/commit/bfa64e0))
- end hungarian attempt ([3231e33](https://github.com/chaoticgoodcomputing/flowthru/commit/3231e33))
- much more spaghetti against the wall. ([7feb39a](https://github.com/chaoticgoodcomputing/flowthru/commit/7feb39a))
- archive dropped neural net because it has eaten enough of my time ([851f8a4](https://github.com/chaoticgoodcomputing/flowthru/commit/851f8a4))
- simplify codecov calls ([5aefd5a](https://github.com/chaoticgoodcomputing/flowthru/commit/5aefd5a))
- resolve nuget build pulling from stale cache ([2ab96d7](https://github.com/chaoticgoodcomputing/flowthru/commit/2ab96d7))
- further codecov fixes ([52be092](https://github.com/chaoticgoodcomputing/flowthru/commit/52be092))
- codecov fix ([f6d31f3](https://github.com/chaoticgoodcomputing/flowthru/commit/f6d31f3))

### ❤️ Thank You

- Spencer Elkington

## 0.5.0 (2026-04-15)

### 🚀 Features

- parallelized pre-flight checks ([90dba94](https://github.com/chaoticgoodcomputing/flowthru/commit/90dba94))
- scheduling strategy system ([42040ef](https://github.com/chaoticgoodcomputing/flowthru/commit/42040ef))
- post-run metadata provider ([a2efd01](https://github.com/chaoticgoodcomputing/flowthru/commit/a2efd01))
- starter on dropped neural net example, fix for enums in arrow ([125d8d6](https://github.com/chaoticgoodcomputing/flowthru/commit/125d8d6))
- spark extension ([#4](https://github.com/chaoticgoodcomputing/flowthru/pull/4))
- funit test aggregation for distributed projects ([066e12b](https://github.com/chaoticgoodcomputing/flowthru/commit/066e12b))

### 🩹 Fixes

- include unreleased conventional commits on new releases ([f92f512](https://github.com/chaoticgoodcomputing/flowthru/commit/f92f512))
- further CI/CD enhancements for nuget flow ([cf0bb18](https://github.com/chaoticgoodcomputing/flowthru/commit/cf0bb18))
- prerelease pack issues resolved ([7825d13](https://github.com/chaoticgoodcomputing/flowthru/commit/7825d13))
- testing for parallelized pre-flight checks ([ee7d58c](https://github.com/chaoticgoodcomputing/flowthru/commit/ee7d58c))
- resolve enum issues with arrow marshalling ([b9d2677](https://github.com/chaoticgoodcomputing/flowthru/commit/b9d2677))
- attempt hungarian solver on dropped neural ([bfa64e0](https://github.com/chaoticgoodcomputing/flowthru/commit/bfa64e0))
- end hungarian attempt ([3231e33](https://github.com/chaoticgoodcomputing/flowthru/commit/3231e33))
- much more spaghetti against the wall. ([7feb39a](https://github.com/chaoticgoodcomputing/flowthru/commit/7feb39a))
- archive dropped neural net because it has eaten enough of my time ([851f8a4](https://github.com/chaoticgoodcomputing/flowthru/commit/851f8a4))
- simplify codecov calls ([5aefd5a](https://github.com/chaoticgoodcomputing/flowthru/commit/5aefd5a))

### ❤️ Thank You

- Spencer Elkington

## 0.4.0 (2026-04-14)

### 🚀 Features

- parallelized pre-flight checks ([90dba94](https://github.com/chaoticgoodcomputing/flowthru/commit/90dba94))
- scheduling strategy system ([42040ef](https://github.com/chaoticgoodcomputing/flowthru/commit/42040ef))
- post-run metadata provider ([a2efd01](https://github.com/chaoticgoodcomputing/flowthru/commit/a2efd01))
- starter on dropped neural net example, fix for enums in arrow ([125d8d6](https://github.com/chaoticgoodcomputing/flowthru/commit/125d8d6))

### 🩹 Fixes

- include unreleased conventional commits on new releases ([f92f512](https://github.com/chaoticgoodcomputing/flowthru/commit/f92f512))
- further CI/CD enhancements for nuget flow ([cf0bb18](https://github.com/chaoticgoodcomputing/flowthru/commit/cf0bb18))
- prerelease pack issues resolved ([7825d13](https://github.com/chaoticgoodcomputing/flowthru/commit/7825d13))
- testing for parallelized pre-flight checks ([ee7d58c](https://github.com/chaoticgoodcomputing/flowthru/commit/ee7d58c))
- resolve enum issues with arrow marshalling ([b9d2677](https://github.com/chaoticgoodcomputing/flowthru/commit/b9d2677))
- attempt hungarian solver on dropped neural ([bfa64e0](https://github.com/chaoticgoodcomputing/flowthru/commit/bfa64e0))
- end hungarian attempt ([3231e33](https://github.com/chaoticgoodcomputing/flowthru/commit/3231e33))
- much more spaghetti against the wall. ([7feb39a](https://github.com/chaoticgoodcomputing/flowthru/commit/7feb39a))
- archive dropped neural net because it has eaten enough of my time ([851f8a4](https://github.com/chaoticgoodcomputing/flowthru/commit/851f8a4))

### ❤️ Thank You

- Spencer Elkington

## 0.3.2 (2026-04-13)

### 🩹 Fixes

- include unreleased conventional commits on new releases ([f92f512](https://github.com/chaoticgoodcomputing/flowthru/commit/f92f512))
- further CI/CD enhancements for nuget flow ([cf0bb18](https://github.com/chaoticgoodcomputing/flowthru/commit/cf0bb18))

### ❤️ Thank You

- Spencer Elkington

## 0.3.1 (2026-04-13)

### 🩹 Fixes

- minor release notes changes ([b9a407a](https://github.com/chaoticgoodcomputing/flowthru/commit/b9a407a))
- resolve publish blocker ([372a28d](https://github.com/chaoticgoodcomputing/flowthru/commit/372a28d))

### ❤️ Thank You

- Spencer Elkington

## 0.3.0 (2026-04-13)

### 🚀 Features

- multithreading implementation ([934adee](https://github.com/chaoticgoodcomputing/flowthru/commit/934adee))
- multithreaded flows ([e0331e5](https://github.com/chaoticgoodcomputing/flowthru/commit/e0331e5))

### 🩹 Fixes

- agent hook ([98c1cad](https://github.com/chaoticgoodcomputing/flowthru/commit/98c1cad))
- programmatic defaults for core counts ([67a1065](https://github.com/chaoticgoodcomputing/flowthru/commit/67a1065))
- corrected log output ([107ceea](https://github.com/chaoticgoodcomputing/flowthru/commit/107ceea))
- correct test assertion on CLI incoming ([780386d](https://github.com/chaoticgoodcomputing/flowthru/commit/780386d))
- add multithread to split pipeline example ([4b7f4af](https://github.com/chaoticgoodcomputing/flowthru/commit/4b7f4af))
- refactor gql to better fit ([c32837b](https://github.com/chaoticgoodcomputing/flowthru/commit/c32837b))

### ❤️ Thank You

- Spencer Elkington

## 0.2.0 (2026-04-13)

### 🚀 Features

- GQL catalog entry extension ([10e2711](https://github.com/chaoticgoodcomputing/flowthru/commit/10e2711))
- GQL example ([eea4da3](https://github.com/chaoticgoodcomputing/flowthru/commit/eea4da3))

### 🩹 Fixes

- improved workflow for actions linting ([7370446](https://github.com/chaoticgoodcomputing/flowthru/commit/7370446))
- lighter-weight initial release test ([e453bce](https://github.com/chaoticgoodcomputing/flowthru/commit/e453bce))

### ❤️ Thank You

- Spencer Elkington

## 0.1.39 (2026-04-11)

### 🩹 Fixes

- resolve issue with packing for nuget ([6543b77](https://github.com/chaoticgoodcomputing/flowthru/commit/6543b77))
- encapsulate draft releases into public updates ([e3fa635](https://github.com/chaoticgoodcomputing/flowthru/commit/e3fa635))
- missing report gen license ([c1fca92](https://github.com/chaoticgoodcomputing/flowthru/commit/c1fca92))
- actions ([a35c026](https://github.com/chaoticgoodcomputing/flowthru/commit/a35c026))

### ❤️ Thank You

- Spencer Elkington

## 0.1.38 (2026-04-11)

### 🩹 Fixes

- resolve warnings ([b9ccaa9](https://github.com/chaoticgoodcomputing/flowthru/commit/b9ccaa9))
- unfuck template and example run process ([91df44d](https://github.com/chaoticgoodcomputing/flowthru/commit/91df44d))
- nx full-hog ([bfbd416](https://github.com/chaoticgoodcomputing/flowthru/commit/bfbd416))
- resolve issues with CI/CD process. ([46fbe0a](https://github.com/chaoticgoodcomputing/flowthru/commit/46fbe0a))
- use affected for testing ([aff20bc](https://github.com/chaoticgoodcomputing/flowthru/commit/aff20bc))
- maybe fix CI? ([29f6678](https://github.com/chaoticgoodcomputing/flowthru/commit/29f6678))
- please fix CI/CD ([7f206ea](https://github.com/chaoticgoodcomputing/flowthru/commit/7f206ea))
- **ci:** wire restore as build dependency via targetDefaults ([aa1eb22](https://github.com/chaoticgoodcomputing/flowthru/commit/aa1eb22))
- **ci:** resolve examples project advanced test directive ([b692139](https://github.com/chaoticgoodcomputing/flowthru/commit/b692139))

### ❤️ Thank You

- Spencer Elkington

# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).
## [0.1.37](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.36...v0.1.37) (2026-04-10)


### Features

* FU002 for warnings on compiler exclusion ([bf5c943](https://github.com/chaoticgoodcomputing/flowthru/commit/bf5c94369230cfe60fdfab94d230c7412dcbcf23))
* funit spaceflights example ([7eddee8](https://github.com/chaoticgoodcomputing/flowthru/commit/7eddee884e8240e231a53803bacb4e53ba025b9d))
* funit test ([dd64001](https://github.com/chaoticgoodcomputing/flowthru/commit/dd64001da91cd02eecac787a9b079aefa41d36e2))
* globs on flow slice ([18ac734](https://github.com/chaoticgoodcomputing/flowthru/commit/18ac734c787244e881160e083e680b1d9ffd3a78))


### Bug Fixes

* funit test discovery ([0dd37b4](https://github.com/chaoticgoodcomputing/flowthru/commit/0dd37b4991b0c6ada13ff92d6136367af6134220))
* major overhaul for nodes, funit ([0a951e9](https://github.com/chaoticgoodcomputing/flowthru/commit/0a951e931afd0e3c7cc501fb3134cd5c5ef919a9))
* resolve program file generation for unit tests ([15df750](https://github.com/chaoticgoodcomputing/flowthru/commit/15df7502a2f5718155336a42b223361f73e5f898))
* resolve python test new directory issue ([fa9a28c](https://github.com/chaoticgoodcomputing/flowthru/commit/fa9a28c305412719fc9ccf6e8c1ae5899d1942e3))
* resolve testing issues ([ba5d296](https://github.com/chaoticgoodcomputing/flowthru/commit/ba5d2963477a8f9ba51a523c9f3b1af8595defb3))
* roslyn pattern-based funit and core codefix libraries ([614cd4d](https://github.com/chaoticgoodcomputing/flowthru/commit/614cd4dab39868ddae359ebfb5285877816c15ea))
* warning issues ([a2b49ef](https://github.com/chaoticgoodcomputing/flowthru/commit/a2b49ef7fda52290043e551ae23056f9e9b1e4b0))


### Documentation

* bunit ([b4b02d1](https://github.com/chaoticgoodcomputing/flowthru/commit/b4b02d13375de5377e000f766d0675aef693f58b))
* docs update ([19e41f7](https://github.com/chaoticgoodcomputing/flowthru/commit/19e41f79be85af6ad0a833fc93d442556fb1708d))
* readme on FUnit example added ([825d53d](https://github.com/chaoticgoodcomputing/flowthru/commit/825d53dc71a23d6a381becc8a996b56edcaecc5c))

## [0.1.36](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.35...v0.1.36) (2026-04-03)


### Bug Fixes

* slice surface and docs updates ([1b032e6](https://github.com/chaoticgoodcomputing/flowthru/commit/1b032e659b28f555cba2b9f07577ed371987771a))


### Documentation

* docs update on slice surface ([1c5206e](https://github.com/chaoticgoodcomputing/flowthru/commit/1c5206e283205399d16c9967ee1caa21528f145c))

## [0.1.35](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.34...v0.1.35) (2026-04-03)


### Bug Fixes

* directory names ([d1ddb23](https://github.com/chaoticgoodcomputing/flowthru/commit/d1ddb23c46b22e29ab617eb6c9f5d6d858370655))
* misc naming convention lags ([90b57e0](https://github.com/chaoticgoodcomputing/flowthru/commit/90b57e0d0b7af021a05aea0b176ffbecb654d9b4))
* resolve missing nuget publish key ([f22a0da](https://github.com/chaoticgoodcomputing/flowthru/commit/f22a0daf8a4925a5031cee60c2301785950ce1ab))

## [0.1.34](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.33...v0.1.34) (2026-04-03)


### Bug Fixes

* bulk correction ([d073eac](https://github.com/chaoticgoodcomputing/flowthru/commit/d073eac69af074eb2a5fdebaf6ff06cff65a193a))
* bulk correction ([37d71a5](https://github.com/chaoticgoodcomputing/flowthru/commit/37d71a5858a3808aebe1d40943023e41e059b917))
* checkpoint: is it finally done? ([68f3cef](https://github.com/chaoticgoodcomputing/flowthru/commit/68f3cef753314cfe9276e39b7398994a2b852808))
* checkpoint: jesus christ ([3b15d3e](https://github.com/chaoticgoodcomputing/flowthru/commit/3b15d3e3652b62650fd618e482e4ea42d363d683))
* consistent naming for registrations ([f42778a](https://github.com/chaoticgoodcomputing/flowthru/commit/f42778a0fa30375708ae8287ed05fdd7f619bb62))
* finalize transition ([1bd3624](https://github.com/chaoticgoodcomputing/flowthru/commit/1bd3624500ba126f268a1831b897dc352ed5b71b))
* minor test fixes ([6681e0a](https://github.com/chaoticgoodcomputing/flowthru/commit/6681e0a95ce55a6e4989d71dc595dae555b67f2c))
* misc bulk replacements ([4e1f4d0](https://github.com/chaoticgoodcomputing/flowthru/commit/4e1f4d0cb4ffd56fb4df6b3b066ba19252f074e7))


### Documentation

* add docfx metadata pipeline (C# => Markdown reference) ([af2b744](https://github.com/chaoticgoodcomputing/flowthru/commit/af2b7441ea8cb604b2291f485b852ccdb7e34cfd))
* almost there ([f232443](https://github.com/chaoticgoodcomputing/flowthru/commit/f23244373e76a7d23607bc237af90b6a2b00f1d2))

## [0.1.33](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.32...v0.1.33) (2026-04-01)


### Features

* extended metadata for catalog sources on data ([d42419d](https://github.com/chaoticgoodcomputing/flowthru/commit/d42419d9d301a19ce53819a88531296fd8fe9e3b))
* multi-arity at pipeline level ([692b5a4](https://github.com/chaoticgoodcomputing/flowthru/commit/692b5a4150af484856202bc997ec3f3c1fd770bb))
* multipipeline retail example ([feba0b5](https://github.com/chaoticgoodcomputing/flowthru/commit/feba0b59403fbe7731ca55c3a85abb1f100831b2))


### Bug Fixes

* example auto-discovery for nested/distributed directories ([ec696a4](https://github.com/chaoticgoodcomputing/flowthru/commit/ec696a4bc1dccf1f6c803f11222dea2ce80ffb72))
* pythonic pipelines rerun uv sync on all builds/runs. ([61a8839](https://github.com/chaoticgoodcomputing/flowthru/commit/61a88391867e686d35d236937ce1a643b53ba1ea))
* resolve CI issue with UV cache ([007fe80](https://github.com/chaoticgoodcomputing/flowthru/commit/007fe80630d535e58d6391d33546af332ea30d05))


### Documentation

* add xdoc ([080baea](https://github.com/chaoticgoodcomputing/flowthru/commit/080baeaba45b8057212fb25767c62d2ae62119d0))
* xdocs adjustments ([1563684](https://github.com/chaoticgoodcomputing/flowthru/commit/15636847013932cd7f5178b79f313e77ce399cf8))

## 0.1.32 (2026-04-01)


### Features

* ability to dry-run for preflight analysis ([fe61f51](https://github.com/chaoticgoodcomputing/flowthru/commit/fe61f516856774f9b827bca3023b4d81127360da))
* add dataset-datatype constraints to disallow nested schemas on data storage types that do not support nesting/non-primitive types ([a0609be](https://github.com/chaoticgoodcomputing/flowthru/commit/a0609be33daf48e96dcbcdd5e2895e627de4a9d8))
* add new MTG atlas example project ([8bc315c](https://github.com/chaoticgoodcomputing/flowthru/commit/8bc315c510359d6b13dde25ad3402f68a77182bb))
* additional comparison pipeline ([2bae1f4](https://github.com/chaoticgoodcomputing/flowthru/commit/2bae1f4bbd48c5c7d9a560f6a8a4348f8eb4d738))
* additional dual efcore-python testing pipeline ([20286c8](https://github.com/chaoticgoodcomputing/flowthru/commit/20286c8b44fb359e1ca6ac9f1199da07ec58d1a7))
* allow for gradient pre-flight checks for better unit testing ([ad8947d](https://github.com/chaoticgoodcomputing/flowthru/commit/ad8947da1882f36a4fbf69d93744e7e29ec3dcfb))
* allow for nodata (unit) node input and ouput ([3c7874e](https://github.com/chaoticgoodcomputing/flowthru/commit/3c7874ee066bdd6e4bc4def84faf8bbeadfc06ff))
* allow for sync node outputs ([fe1778c](https://github.com/chaoticgoodcomputing/flowthru/commit/fe1778c8c0a41f518613d8649a4f22f749bd1e87))
* allow plaintext description on pipeline nodes ([83fd041](https://github.com/chaoticgoodcomputing/flowthru/commit/83fd041ca552237f09d0b66afab8af456424b720))
* allow schemas to have required members ([31dc519](https://github.com/chaoticgoodcomputing/flowthru/commit/31dc5192da56f700def0c502d242f29768c1775e))
* begin testing framework ([074f37e](https://github.com/chaoticgoodcomputing/flowthru/commit/074f37ed07b63948fadfa6219f00e7f269ae2d47))
* better analyzer for missing pipeline requirements ([569816e](https://github.com/chaoticgoodcomputing/flowthru/commit/569816efd77a38b5cabc61eddce64f84dcb4e0da))
* catalog-level definition of inspection levels ([c6ef393](https://github.com/chaoticgoodcomputing/flowthru/commit/c6ef393e23d2916e28b353246c9b0e1fbe945b8c))
* completed efcore plugin refactor ([769952d](https://github.com/chaoticgoodcomputing/flowthru/commit/769952d8f7f448b7e7f007680e1821a91224e745))
* configuration options for metadata providers ([4eb2596](https://github.com/chaoticgoodcomputing/flowthru/commit/4eb2596ddab58bb7ae45ef1a55cd9fbc808ac265))
* consolidate setup into FlowthruApplication builder, migrate critical code from test-flights to library code ([1fbc156](https://github.com/chaoticgoodcomputing/flowthru/commit/1fbc156ea880362fecedf7cafb578679b0e34409))
* create centralized SerializedLabel anno for universal label serialization ([a6ca4e1](https://github.com/chaoticgoodcomputing/flowthru/commit/a6ca4e11c15f4f0522f540f27c88c33fd8671ed3))
* create oracle text full/partial embedding dataset ([8ea8e29](https://github.com/chaoticgoodcomputing/flowthru/commit/8ea8e2946c70216da02bf0b7fdeabe3091631b11))
* custom ratchet testing architecture ([b9ce539](https://github.com/chaoticgoodcomputing/flowthru/commit/b9ce5390bbfa4184badb29ef5014f6b2cc5b7ea8))
* distributed catalog entries ([a3de8af](https://github.com/chaoticgoodcomputing/flowthru/commit/a3de8af589fa7f35bfafc6f452b7eedf5d651b69))
* dummy pipeline template ([2afd606](https://github.com/chaoticgoodcomputing/flowthru/commit/2afd6067822fbab227ccca73feb74f19ee0b84ea))
* efcore extension ([085f8d0](https://github.com/chaoticgoodcomputing/flowthru/commit/085f8d0819d8a64417d0ba12376b24f49cd1ab70))
* embedding pipeline example ([e0d5276](https://github.com/chaoticgoodcomputing/flowthru/commit/e0d5276e538f0607d572d1066ac45e24be330981))
* enum serialization annotations ([a3eb127](https://github.com/chaoticgoodcomputing/flowthru/commit/a3eb1272c793bab51039f60c22c861b76d9491a5))
* flexible & extensible catalogentries ([e676bc1](https://github.com/chaoticgoodcomputing/flowthru/commit/e676bc12c1720a29b101cc7106915fc4a55145f5))
* force increment change ([06d3522](https://github.com/chaoticgoodcomputing/flowthru/commit/06d3522b3c2d90ab371cb80aeb5c4c7cb98559e8))
* functional ml.net wrapper start ([958b29a](https://github.com/chaoticgoodcomputing/flowthru/commit/958b29a82a3c10730731a8f55feb47023c802af8))
* further mast coverage ([b276d6c](https://github.com/chaoticgoodcomputing/flowthru/commit/b276d6c4e77d6c95674812e32ae48ad3a731cf03))
* generic file catalog entry ([e9794aa](https://github.com/chaoticgoodcomputing/flowthru/commit/e9794aac2f0fb0bf7f48fe7f47aaa78686f64ea5))
* improved DAG metadata output for full/active on run ([c3b98e9](https://github.com/chaoticgoodcomputing/flowthru/commit/c3b98e9dee6d5dc3bbe5c1c51890eaeb75a7bcee))
* initial library setup ([e1312a3](https://github.com/chaoticgoodcomputing/flowthru/commit/e1312a3332453dbeea26057ba1e5881697a05f90))
* internal umap timing reports ([7f79ba4](https://github.com/chaoticgoodcomputing/flowthru/commit/7f79ba49f3a2fac2507e8c1d306ae2ae9c52bc2c))
* json data catalog implementation ([0918226](https://github.com/chaoticgoodcomputing/flowthru/commit/0918226b2fc435fe06210fb69997df71c2aba5db))
* kedro iris starter ([8859c17](https://github.com/chaoticgoodcomputing/flowthru/commit/8859c17197036a19d545f1f8934aed710ff76cdb))
* magic AST ([94b4d99](https://github.com/chaoticgoodcomputing/flowthru/commit/94b4d99a2f2cb0997b7966b05ce9c01c44185645))
* magic atlas accurate umap ([488b81c](https://github.com/chaoticgoodcomputing/flowthru/commit/488b81c6ae11d46e18be226de0ead44d1ffe78ef))
* magic atlas embedding distribution analysis ([3871d2d](https://github.com/chaoticgoodcomputing/flowthru/commit/3871d2dc1f9e54f316a3b41b868c2533f394c2ce))
* magicatlas k-means clustering analytics ([e1f756d](https://github.com/chaoticgoodcomputing/flowthru/commit/e1f756df2441f9d448506d7c88167bc77f445ba7))
* magicatlas k-means clustering analytics ([cebd25c](https://github.com/chaoticgoodcomputing/flowthru/commit/cebd25c9133a6834a9cb6668f61be3b6a02b0f94))
* mast error code system, superpower install ([4578f93](https://github.com/chaoticgoodcomputing/flowthru/commit/4578f931e312cea92a2e88f930d6c4640d22be34))
* mast revamp, unit tests ([7fb7611](https://github.com/chaoticgoodcomputing/flowthru/commit/7fb7611b19ce84153294c7c094ac7d36911a0d1d))
* mast testing, ast ([55c632c](https://github.com/chaoticgoodcomputing/flowthru/commit/55c632c605535488bf63761f362ee62a2309b26c))
* metadata analysis in JSON and Mermaid form ([ce56eae](https://github.com/chaoticgoodcomputing/flowthru/commit/ce56eae2f27b302e9ff5a28a9f3286ee3a71a69a))
* move x-validate to data science portion to spice dag ([c9523aa](https://github.com/chaoticgoodcomputing/flowthru/commit/c9523aaa59444be894f4a88a753e888425951340))
* nuget publish action flow ([71c9e49](https://github.com/chaoticgoodcomputing/flowthru/commit/71c9e49c328c700c27864fecf5648b3fd1d93998))
* pca clustering, pipeline ([b806414](https://github.com/chaoticgoodcomputing/flowthru/commit/b80641489743693dd7ced049b693be812e48a7b5))
* pipeline builder addnode overloads ([a619aeb](https://github.com/chaoticgoodcomputing/flowthru/commit/a619aeb3b8778f0202e4ef6dbebb6faa0db9acbf))
* pipeline slicing ([a16fecc](https://github.com/chaoticgoodcomputing/flowthru/commit/a16fecc42dac9981dcfa30715ce5ee48aa4b4331))
* pure kedro spaceflights example ([cc5b8ac](https://github.com/chaoticgoodcomputing/flowthru/commit/cc5b8ac9d72b4d963ce637dd65b3548a035c9200))
* pythonic nodes ([#6](https://github.com/chaoticgoodcomputing/flowthru/issues/6)) ([b0289a4](https://github.com/chaoticgoodcomputing/flowthru/commit/b0289a43acce95678bd093af90f2b33f1d2d201c))
* required parameter support for schemas ([ac9aec1](https://github.com/chaoticgoodcomputing/flowthru/commit/ac9aec1f10a9aa6ed4a2b02ab9bc431955d78bde))
* retail data example ([ecfdcda](https://github.com/chaoticgoodcomputing/flowthru/commit/ecfdcdafc60c5ef551a2aba2b62456b1923d9c52))
* run all pipelines as unified dag ([68da6ab](https://github.com/chaoticgoodcomputing/flowthru/commit/68da6abfae0e48c8c3da8d9615476d03165ee65b))
* scryfall card processing ([79aa48b](https://github.com/chaoticgoodcomputing/flowthru/commit/79aa48be50fabe2166e4243b056aa871c6d2ce70))
* service-based API surface changes ([925f38d](https://github.com/chaoticgoodcomputing/flowthru/commit/925f38d4211b636799df9c4c6c44f5650b40264e))
* simplify node pipeline registration type param requirements to remove redundant information ([69efa58](https://github.com/chaoticgoodcomputing/flowthru/commit/69efa58330024f746e5dcc752f5b07a3b9ac2f79))
* sparse matrix optimizations ([ebd6988](https://github.com/chaoticgoodcomputing/flowthru/commit/ebd6988382ee4a8898fae98cb197f4ed9fcb12c7))
* specify empty EFCore tables as errors ([802326c](https://github.com/chaoticgoodcomputing/flowthru/commit/802326cb256ac447eb0787bc0933af8f53bb0821))
* specify empty EFCore tables as errors ([b622aeb](https://github.com/chaoticgoodcomputing/flowthru/commit/b622aebfe8d795873774de2128d2189603987afc))
* starter umap comparison tests ([8dbc537](https://github.com/chaoticgoodcomputing/flowthru/commit/8dbc5372db126f171f0ae773fc83e7855e81ccdd))
* strategized umap ([c69eb27](https://github.com/chaoticgoodcomputing/flowthru/commit/c69eb271480deb1859001266cfc473e1eb79825a))
* stronger onboarding processes ([#8](https://github.com/chaoticgoodcomputing/flowthru/issues/8)) ([8939c37](https://github.com/chaoticgoodcomputing/flowthru/commit/8939c37d81f411f567985a3ea06f7f00de858b8f))
* templating process ([acba958](https://github.com/chaoticgoodcomputing/flowthru/commit/acba958e439c5ded6e94169c8a92c04d834af38f))
* testing process for template pipeline creation ([501ddae](https://github.com/chaoticgoodcomputing/flowthru/commit/501ddaedd20d92bd4ab10b7e6a56e6a3e8cb5406))
* tiebreaking jiggle on atlas umap, to break up single-value columns ([5bb4522](https://github.com/chaoticgoodcomputing/flowthru/commit/5bb4522de1a5d3e0391b8b9f830dc5b79c152c9f))
* umap first stab ([50f0552](https://github.com/chaoticgoodcomputing/flowthru/commit/50f05529c4dbbb2b0a7a232a5afeb7c57b8c80f0))
* umap graph init and gradiant speedups ([71dfb07](https://github.com/chaoticgoodcomputing/flowthru/commit/71dfb0709015546dca542a5d81f43010ae39fcfa))
* umap optimizations ([d51477d](https://github.com/chaoticgoodcomputing/flowthru/commit/d51477d71bd97f7714aae6eb7226bb12bb282347))
* umap optimizations, parallelization ([eaa2418](https://github.com/chaoticgoodcomputing/flowthru/commit/eaa2418dee8eddec1d15af56f9a4f1b8daa79ebf))
* umap opts, applied to magic atlas ([d910e11](https://github.com/chaoticgoodcomputing/flowthru/commit/d910e1125c186caf650ad6365a59fca56dfe393c))
* upload ML and ML.NET flowthru extensions as separate packages ([9898bc5](https://github.com/chaoticgoodcomputing/flowthru/commit/9898bc5a953da966f6aadd1e2ac9d97d125c5f94))
* use verify for ratchet-style testing ([0ccea9f](https://github.com/chaoticgoodcomputing/flowthru/commit/0ccea9f74ba44523ab47ff3dda475b5f4f84bac1))
* vscode snippets ([1aca658](https://github.com/chaoticgoodcomputing/flowthru/commit/1aca65878abd705cd3badb77e788220706efe896))


### Bug Fixes

* add datasets docs structure and initial kedro data ([f787cc6](https://github.com/chaoticgoodcomputing/flowthru/commit/f787cc6560e4f9da9cd25a445773191c0b6713ce))
* add dependsOn to publish target and remove explicit build command ([7b06b73](https://github.com/chaoticgoodcomputing/flowthru/commit/7b06b73ca22d0a64ef8f2b85806e30b7247f22e9))
* add missing assertion in test method ([ed5f3f1](https://github.com/chaoticgoodcomputing/flowthru/commit/ed5f3f1c0dbbb37b03af34d59dccf37e0dee9619))
* add missing curly in tests ([f161ce5](https://github.com/chaoticgoodcomputing/flowthru/commit/f161ce5dafc57938dddb0423e2beabdabe3dea9b))
* add retail data example to solution ([7aa36f2](https://github.com/chaoticgoodcomputing/flowthru/commit/7aa36f217ce2067f75dc17cab690bcce4b839762))
* add self-reference graph construction tests ([3a53d79](https://github.com/chaoticgoodcomputing/flowthru/commit/3a53d79ae16a93fdacd420002cf9aac1150efe57))
* Added more functionality to IFlowthruService ([#7](https://github.com/chaoticgoodcomputing/flowthru/issues/7)) ([690232b](https://github.com/chaoticgoodcomputing/flowthru/commit/690232b581af081a84d06104c7b86cf95b770bce))
* allow CI workflow to run when called by release workflow ([5d5cf69](https://github.com/chaoticgoodcomputing/flowthru/commit/5d5cf697ae7d4a6e5f7a68a8a234e524ef7d4c47))
* analyzer check for missing config ([b43a99d](https://github.com/chaoticgoodcomputing/flowthru/commit/b43a99dbedb54390720b7c8dfb40c0a895f02c74))
* better mast reporting ([9791efd](https://github.com/chaoticgoodcomputing/flowthru/commit/9791efd0b13e6197e1ec3addb3a88b39cba7f81a))
* break up flowthru libraries into less monolithic pieces, with an all-in barrel export package ([f681074](https://github.com/chaoticgoodcomputing/flowthru/commit/f681074fc51d233ed534e3b325b2e02872dc2319))
* cancellation token interface tweaks ([97252e7](https://github.com/chaoticgoodcomputing/flowthru/commit/97252e78d9a242c71551d98e521a82d41ff7605b))
* cancellation token respect ([0d74aaf](https://github.com/chaoticgoodcomputing/flowthru/commit/0d74aaffcc5d21d16d837392cbbcb93036b2994f))
* chromium pre-download ([0a2b74c](https://github.com/chaoticgoodcomputing/flowthru/commit/0a2b74c827de505ada405d0b34ceac9c872f72c9))
* cleanup for unignored files & metadata configuration ([f5b480f](https://github.com/chaoticgoodcomputing/flowthru/commit/f5b480fe8bc7602a3c438ebb7d14474f68c8cf9c))
* clear all previous data files ([fb3aaf4](https://github.com/chaoticgoodcomputing/flowthru/commit/fb3aaf4cf2ed271cafa2cdf9bdbbf446186b7289))
* configure Chromium for CI environment ([43907d5](https://github.com/chaoticgoodcomputing/flowthru/commit/43907d5c14813f3b1847f458d0b85d52bdd92234))
* conform examples to thin CLI wrap ([96ec378](https://github.com/chaoticgoodcomputing/flowthru/commit/96ec378c1a902c539d5c80b6e28c449c5d0446fc))
* consistent naming for catalog entry extensions in additional nuget packages ([ae2d97b](https://github.com/chaoticgoodcomputing/flowthru/commit/ae2d97b2e988c1ccd068f194944420a62806fea6))
* consolidate CI and release into single workflow ([42ea370](https://github.com/chaoticgoodcomputing/flowthru/commit/42ea37079ca067d470a2e258ab8e9c5f3ef64df4))
* correct baseline UMAP implementation ([061d31b](https://github.com/chaoticgoodcomputing/flowthru/commit/061d31b4df182a28cb3926672c4137a20c89e014))
* correction to template versioning script ([e16a6e0](https://github.com/chaoticgoodcomputing/flowthru/commit/e16a6e0c0b99bf12f09bed7fff7632f368349ffe))
* do not attempt to pack source generators ([0f58cb7](https://github.com/chaoticgoodcomputing/flowthru/commit/0f58cb75ce0221cfc863bfcb5279bd14599a890b))
* example projects now use source generator for schema typing ([963d11e](https://github.com/chaoticgoodcomputing/flowthru/commit/963d11e3763a42c50843ee177200e814d3d153a2))
* factory return types on catalog entries ([e064ecb](https://github.com/chaoticgoodcomputing/flowthru/commit/e064ecb72b90bbb6fd95034dd4a46490c7664574))
* fix compilation in atlas umap ([82d85d4](https://github.com/chaoticgoodcomputing/flowthru/commit/82d85d430ced5f53939e60663c7824eab8453754))
* fix data io directory paths, catalog ([cc4f246](https://github.com/chaoticgoodcomputing/flowthru/commit/cc4f246cb6be495ce5e16dd532ba7f472abe4f86))
* fix gitignore in example projects ([ffee26b](https://github.com/chaoticgoodcomputing/flowthru/commit/ffee26b91f321dd73736c14591058cd62505da69))
* fix json (de)serial for nested dict ([403a9d1](https://github.com/chaoticgoodcomputing/flowthru/commit/403a9d1ea78af9afa964c8ad377cf5a1cdbd6f03))
* fix NX target in Actions ([e6ba1f1](https://github.com/chaoticgoodcomputing/flowthru/commit/e6ba1f1843041da4d914669d64a0b20451c2f274))
* fix parquet deserialization of enum types ([6df3267](https://github.com/chaoticgoodcomputing/flowthru/commit/6df3267eec7d1fbeec4b8cdd7656711fdf868066))
* ignore files ([a849f9c](https://github.com/chaoticgoodcomputing/flowthru/commit/a849f9c6efe9b29d3ac95a17b4b348fcc724bf2a))
* improved handling of nested/flat schema detection for BCL types ([8ae8da1](https://github.com/chaoticgoodcomputing/flowthru/commit/8ae8da18875798196460464d0a57f0bf9be62c0d))
* include Kedro reference data for Spaceflights.Custom ([67474fa](https://github.com/chaoticgoodcomputing/flowthru/commit/67474fa7b493352d763b2de6e60222ef4af513c2))
* include kedro source data, include notice for license ([9a65834](https://github.com/chaoticgoodcomputing/flowthru/commit/9a658343414b23afe1fc43904af00ae36abaa25a))
* include uv locks ([84e69e7](https://github.com/chaoticgoodcomputing/flowthru/commit/84e69e7c227ae3844081ca7b0f55a713fb52ad62))
* internal restructure for inspectability ([c2d59e5](https://github.com/chaoticgoodcomputing/flowthru/commit/c2d59e56d8d9a3d5d2ed11baf6d9f43dc3ec7191))
* mast cost processing ([0324b23](https://github.com/chaoticgoodcomputing/flowthru/commit/0324b230f928f7e9078491f6b19f5b60809c28df))
* match ml.next namespaces with ml.net ([75d782c](https://github.com/chaoticgoodcomputing/flowthru/commit/75d782c2a3f67ac82d04a0c4875e6fe15da93b8e))
* minor updates ([32445d5](https://github.com/chaoticgoodcomputing/flowthru/commit/32445d5f3c47a5cfda3c1ef72ec3d553fa05d64c))
* ml.next test singlethreading to avoid RNG race condition ([8a85030](https://github.com/chaoticgoodcomputing/flowthru/commit/8a85030f58fb46cd5e5c606286e6e7d9bb40a5ad))
* more flexible template example tests ([f50de8c](https://github.com/chaoticgoodcomputing/flowthru/commit/f50de8c04ad3c5ebce77fd0566d679e9005822b0))
* move-away from phantom types within UMAP metrics ([c5441a1](https://github.com/chaoticgoodcomputing/flowthru/commit/c5441a17136793ba647901468cfa526890a811ec))
* multi-package static factory pattern for catalogentries ([b79370e](https://github.com/chaoticgoodcomputing/flowthru/commit/b79370e8d3c6beaaf92612ddbc59ad4504de20e6))
* nuget deploy ([365f13e](https://github.com/chaoticgoodcomputing/flowthru/commit/365f13e141d76f218d386bbb9e4897e90b9757a3))
* nuget package restore issue (again) ([92cdd8b](https://github.com/chaoticgoodcomputing/flowthru/commit/92cdd8bec127e8b93ca8b6c7b22e3a80a765b456))
* nuget publish ([940762d](https://github.com/chaoticgoodcomputing/flowthru/commit/940762d830714997755b57cd0677a870b00b6f26))
* nuget updates ([1de6fe1](https://github.com/chaoticgoodcomputing/flowthru/commit/1de6fe169216a56d73aa30524a874a4174a7213e))
* nx-dotnet/dotnet setup order fix on action ([a3bc222](https://github.com/chaoticgoodcomputing/flowthru/commit/a3bc222e8b62bd991aae463a37c83ca96266f5b5))
* optimizations for Chromium usage during testing ([a843068](https://github.com/chaoticgoodcomputing/flowthru/commit/a843068fd1a2a304ca2dd6f3d010e38732d3cb62))
* parquet load issues ([7119849](https://github.com/chaoticgoodcomputing/flowthru/commit/7119849bd4236c3bc6fcb93ec97277716aaec326))
* parquet loading tactics updated to correct nulls ([4130509](https://github.com/chaoticgoodcomputing/flowthru/commit/4130509ba1d50ebfce674c69755f23339520619a))
* phantom readmes as temp for build ([9f93336](https://github.com/chaoticgoodcomputing/flowthru/commit/9f9333683e3ad957a18bd262874a7cabd644491c))
* prep pythonic templates, tests for CI ([56254b5](https://github.com/chaoticgoodcomputing/flowthru/commit/56254b519af9b8fbff9cdb3508f5c0ff27c71654))
* project.json change ([aa03cb4](https://github.com/chaoticgoodcomputing/flowthru/commit/aa03cb48470aacc9c55a444eb3f56e269860e161))
* purge retaildata from test, sln records ([db63b23](https://github.com/chaoticgoodcomputing/flowthru/commit/db63b23c2538e9823b87f282a82b009baa5f9969))
* purge retaildata test ([9ba0376](https://github.com/chaoticgoodcomputing/flowthru/commit/9ba037690978ee38c4696ac52291de09b3b44500))
* refactor kedro custom example to use proper data layout ([c84de20](https://github.com/chaoticgoodcomputing/flowthru/commit/c84de20a5c0aa45989235322145c48d042732c58))
* release ([ea23e9d](https://github.com/chaoticgoodcomputing/flowthru/commit/ea23e9d0c75e70b2d66c4a809413862a5024b11f))
* remove columnname ([a490de0](https://github.com/chaoticgoodcomputing/flowthru/commit/a490de0b4f65aa1ffd2964ff9784d67bf2b4ec35))
* remove deprecated alpha libraries ([df73c62](https://github.com/chaoticgoodcomputing/flowthru/commit/df73c62523039a5f8aa3e9c0ddd0fd1b9b445b53))
* remove ghost data loading python file ([11e09a4](https://github.com/chaoticgoodcomputing/flowthru/commit/11e09a4a951aededf598634707e5e0d3be4c50eb))
* remove kept metadata files ([fb0748f](https://github.com/chaoticgoodcomputing/flowthru/commit/fb0748ff301dad623205af005844430a06bae21f))
* remove languageext v5 upstream dep ([21b7554](https://github.com/chaoticgoodcomputing/flowthru/commit/21b7554ed36099760c09f066f1a24976d583c3f0))
* remove large data files that cause clone death ([9c8018f](https://github.com/chaoticgoodcomputing/flowthru/commit/9c8018f90a6807ed89a4e3cc78bcf2ec012894bc))
* remove side effects from image render nodes ([5fce6f5](https://github.com/chaoticgoodcomputing/flowthru/commit/5fce6f596dd4934833be91c0327a399b2f2f9ed3))
* remove timestamp from kedro custom to avoid false stats updates ([e8c4bbf](https://github.com/chaoticgoodcomputing/flowthru/commit/e8c4bbffedd910d97d9f3ff1b0c58a10df24fad2))
* remove unit test for discovery count ([b451f6d](https://github.com/chaoticgoodcomputing/flowthru/commit/b451f6d233e3b4cce53f53f3b4fc73ed04d609a5))
* resolve API surface areas between MagicAtlas->MagicAST ([2faf982](https://github.com/chaoticgoodcomputing/flowthru/commit/2faf98264d2dca31e48db7a45c4dda0ac248f920))
* resolve CI/CD double-tap test issue ([1ad8fde](https://github.com/chaoticgoodcomputing/flowthru/commit/1ad8fde44c38448ef1872e04fc2bf84e48bffc3d))
* resolve empty template creation issue ([#11](https://github.com/chaoticgoodcomputing/flowthru/issues/11)) ([78f3bf8](https://github.com/chaoticgoodcomputing/flowthru/commit/78f3bf808b951ee0491792228389aa764e7dfd5f))
* resolve issues with NX command. ([3f98a9e](https://github.com/chaoticgoodcomputing/flowthru/commit/3f98a9ead90d8fc89e5c5eff20128146cc4f957a))
* resolve nuget pack error during template testing. ([96caf69](https://github.com/chaoticgoodcomputing/flowthru/commit/96caf69c7a056b462373f19840086aa0046f3f3e))
* resolve python venv resolution hiccup and add appropriate python worker logs ([#9](https://github.com/chaoticgoodcomputing/flowthru/issues/9)) ([32b1685](https://github.com/chaoticgoodcomputing/flowthru/commit/32b16858bc4137ead2948cebabd245ca0e64bd18))
* restructure pack pipeline ([ad783d1](https://github.com/chaoticgoodcomputing/flowthru/commit/ad783d109b0df7a299426feb796970126a832c9b))
* rollback umap opts ([6f5e329](https://github.com/chaoticgoodcomputing/flowthru/commit/6f5e32965f1aa47df71ed5b57182cffa688b4522))
* separate reviews preprocessing to separate node, strengthen null value check with PDV ([2976e6e](https://github.com/chaoticgoodcomputing/flowthru/commit/2976e6e11201a941d9be156138d28becb24af06e))
* service changes on test fixtures ([98f6fab](https://github.com/chaoticgoodcomputing/flowthru/commit/98f6fabb03413cb46c80d149652a24e628b8f735))
* service disposal on CLI ([bf30640](https://github.com/chaoticgoodcomputing/flowthru/commit/bf306409c375534099db744561d19aa851d1df8b))
* simplification for scalar name ([cbd0881](https://github.com/chaoticgoodcomputing/flowthru/commit/cbd088134b861b11058ba15266312478352148a7))
* skip EnsureSourceGeneratorBuilt target when NoBuild is true ([0974bbd](https://github.com/chaoticgoodcomputing/flowthru/commit/0974bbd1d72f122d7bfb3d1bf644758840b5cabc))
* small testing service disposal fixes ([9fbb8b3](https://github.com/chaoticgoodcomputing/flowthru/commit/9fbb8b3e24b99959888e2cf0a00b4ccfd32e2f6e))
* solution fixes ([46a14c5](https://github.com/chaoticgoodcomputing/flowthru/commit/46a14c5a0560b30fb004a6f33a3d2c4ee5b7caba))
* **SpaceflightsPythonEFCore:** track schema/catalog files excluded by .gitignore ([c72e4bc](https://github.com/chaoticgoodcomputing/flowthru/commit/c72e4bcc4a16ce991297b2b8ddbed0d3309bf921))
* split up CI/CD task into test and release ([380e594](https://github.com/chaoticgoodcomputing/flowthru/commit/380e59438abd7291b3fe6a5078fc203bd3635196))
* stale docs removed ([1d553d4](https://github.com/chaoticgoodcomputing/flowthru/commit/1d553d494bc30de7ec388f86daa1034a0baa98d2))
* sync flowthru package versions across all packages ([f739025](https://github.com/chaoticgoodcomputing/flowthru/commit/f739025b398605a93a038b4955faaa6a12330cd6))
* tutorial docs ([d60866f](https://github.com/chaoticgoodcomputing/flowthru/commit/d60866fc23af0daf241c640fa96eec64597dd566))
* unsealed pipelineexecutionrequest ([279d6de](https://github.com/chaoticgoodcomputing/flowthru/commit/279d6dece553d99cc03599a67a5dfd34bbe795cd))


### Documentation

* add dotnext ([e20c9f9](https://github.com/chaoticgoodcomputing/flowthru/commit/e20c9f91f1d24bf342527d69dfc688d69818d660))
* anatomy of a pipeline ([51eb185](https://github.com/chaoticgoodcomputing/flowthru/commit/51eb185d2401dc19c4ad4881335caf145aff68b8))
* doc comments on pure spaceflights ([9fcfb5c](https://github.com/chaoticgoodcomputing/flowthru/commit/9fcfb5c44b1b5b20075f61f5aa0ad0fc8eb4ed83))
* docs contributor guide ([62a7fec](https://github.com/chaoticgoodcomputing/flowthru/commit/62a7fec7b1e05d84131c6db58f90afa7c7072b13))
* docs start ([eedff91](https://github.com/chaoticgoodcomputing/flowthru/commit/eedff9197ad4802f1eaccea513393ca944ac1be0))
* minor atlas doc changes ([b56039e](https://github.com/chaoticgoodcomputing/flowthru/commit/b56039ee7b9128bf12661406995256bc2ff1b893))
* purge pipeline slop ([2da7561](https://github.com/chaoticgoodcomputing/flowthru/commit/2da75618b97f7351ef561fe75b5a682a11586d4c))
* small docs update ([abbcaf5](https://github.com/chaoticgoodcomputing/flowthru/commit/abbcaf5c69f36f8ba3565429a0a9ceb5708c1b6d))
* test suite docs ([4ae8eca](https://github.com/chaoticgoodcomputing/flowthru/commit/4ae8ecaef65f6e600c0829e84a3b384b9ac3a3b8))
* tutorial improvements ([3488267](https://github.com/chaoticgoodcomputing/flowthru/commit/3488267c20e750c428442fa6d7c22a64ea1675c7))
* update flowthru docs ([fbe08f5](https://github.com/chaoticgoodcomputing/flowthru/commit/fbe08f5b9196aca0e0dbcbaad9fa05f02c184a92))
* update readme ([929cc64](https://github.com/chaoticgoodcomputing/flowthru/commit/929cc6413ab4b4db0aea5f1283a120b66d860845))
* xdocs cleanup ([5ad7d2e](https://github.com/chaoticgoodcomputing/flowthru/commit/5ad7d2ef778ae6d4458df88e23bc23e303c8a4c8))
* xdocs cython ([bc58f7a](https://github.com/chaoticgoodcomputing/flowthru/commit/bc58f7ae50db6c0570c64920f3c5de3a4495a193))

## [0.1.31](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.30...v0.1.31) (2026-03-30)


### Bug Fixes

* break up flowthru libraries into less monolithic pieces, with an all-in barrel export package ([f681074](https://github.com/chaoticgoodcomputing/flowthru/commit/f681074fc51d233ed534e3b325b2e02872dc2319))

## [0.1.30](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.29...v0.1.30) (2026-03-19)


### Bug Fixes

* improved handling of nested/flat schema detection for BCL types ([8ae8da1](https://github.com/chaoticgoodcomputing/flowthru/commit/8ae8da18875798196460464d0a57f0bf9be62c0d))
* simplification for scalar name ([cbd0881](https://github.com/chaoticgoodcomputing/flowthru/commit/cbd088134b861b11058ba15266312478352148a7))

## [0.1.29](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.28...v0.1.29) (2026-03-19)


### Bug Fixes

* cleanup for unignored files & metadata configuration ([f5b480f](https://github.com/chaoticgoodcomputing/flowthru/commit/f5b480fe8bc7602a3c438ebb7d14474f68c8cf9c))
* clear all previous data files ([fb3aaf4](https://github.com/chaoticgoodcomputing/flowthru/commit/fb3aaf4cf2ed271cafa2cdf9bdbbf446186b7289))
* ignore files ([a849f9c](https://github.com/chaoticgoodcomputing/flowthru/commit/a849f9c6efe9b29d3ac95a17b4b348fcc724bf2a))
* remove kept metadata files ([fb0748f](https://github.com/chaoticgoodcomputing/flowthru/commit/fb0748ff301dad623205af005844430a06bae21f))

## [0.1.28](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.27...v0.1.28) (2026-03-18)


### Features

* additional dual efcore-python testing pipeline ([20286c8](https://github.com/chaoticgoodcomputing/flowthru/commit/20286c8b44fb359e1ca6ac9f1199da07ec58d1a7))


### Bug Fixes

* **SpaceflightsPythonEFCore:** track schema/catalog files excluded by .gitignore ([c72e4bc](https://github.com/chaoticgoodcomputing/flowthru/commit/c72e4bcc4a16ce991297b2b8ddbed0d3309bf921))

## [0.1.27](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.26...v0.1.27) (2026-03-18)


### Features

* completed efcore plugin refactor ([769952d](https://github.com/chaoticgoodcomputing/flowthru/commit/769952d8f7f448b7e7f007680e1821a91224e745))


### Bug Fixes

* factory return types on catalog entries ([e064ecb](https://github.com/chaoticgoodcomputing/flowthru/commit/e064ecb72b90bbb6fd95034dd4a46490c7664574))
* remove timestamp from kedro custom to avoid false stats updates ([e8c4bbf](https://github.com/chaoticgoodcomputing/flowthru/commit/e8c4bbffedd910d97d9f3ff1b0c58a10df24fad2))
* resolve nuget pack error during template testing. ([96caf69](https://github.com/chaoticgoodcomputing/flowthru/commit/96caf69c7a056b462373f19840086aa0046f3f3e))

## [0.1.26](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.25...v0.1.26) (2026-03-11)


### Bug Fixes

* resolve empty template creation issue ([#11](https://github.com/chaoticgoodcomputing/flowthru/issues/11)) ([78f3bf8](https://github.com/chaoticgoodcomputing/flowthru/commit/78f3bf808b951ee0491792228389aa764e7dfd5f))

## [0.1.25](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.24...v0.1.25) (2026-03-11)


### Features

* stronger onboarding processes ([#8](https://github.com/chaoticgoodcomputing/flowthru/issues/8)) ([8939c37](https://github.com/chaoticgoodcomputing/flowthru/commit/8939c37d81f411f567985a3ea06f7f00de858b8f))


### Bug Fixes

* resolve python venv resolution hiccup and add appropriate python worker logs ([#9](https://github.com/chaoticgoodcomputing/flowthru/issues/9)) ([32b1685](https://github.com/chaoticgoodcomputing/flowthru/commit/32b16858bc4137ead2948cebabd245ca0e64bd18))

## [0.1.24](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.23...v0.1.24) (2026-03-09)


### Bug Fixes

* Added more functionality to IFlowthruService ([#7](https://github.com/chaoticgoodcomputing/flowthru/issues/7)) ([690232b](https://github.com/chaoticgoodcomputing/flowthru/commit/690232b581af081a84d06104c7b86cf95b770bce))

## [0.1.23](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.22...v0.1.23) (2026-03-09)


### Features

* pythonic nodes ([#6](https://github.com/chaoticgoodcomputing/flowthru/issues/6)) ([b0289a4](https://github.com/chaoticgoodcomputing/flowthru/commit/b0289a43acce95678bd093af90f2b33f1d2d201c))


### Bug Fixes

* fix gitignore in example projects ([ffee26b](https://github.com/chaoticgoodcomputing/flowthru/commit/ffee26b91f321dd73736c14591058cd62505da69))
* include uv locks ([84e69e7](https://github.com/chaoticgoodcomputing/flowthru/commit/84e69e7c227ae3844081ca7b0f55a713fb52ad62))
* prep pythonic templates, tests for CI ([56254b5](https://github.com/chaoticgoodcomputing/flowthru/commit/56254b519af9b8fbff9cdb3508f5c0ff27c71654))

## [0.1.22](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.7...v0.1.22) (2026-03-06)


### Features

* allow for sync node outputs ([fe1778c](https://github.com/chaoticgoodcomputing/flowthru/commit/fe1778c8c0a41f518613d8649a4f22f749bd1e87))
* dummy pipeline template ([2afd606](https://github.com/chaoticgoodcomputing/flowthru/commit/2afd6067822fbab227ccca73feb74f19ee0b84ea))
* efcore extension ([085f8d0](https://github.com/chaoticgoodcomputing/flowthru/commit/085f8d0819d8a64417d0ba12376b24f49cd1ab70))
* improved DAG metadata output for full/active on run ([c3b98e9](https://github.com/chaoticgoodcomputing/flowthru/commit/c3b98e9dee6d5dc3bbe5c1c51890eaeb75a7bcee))
* kedro iris starter ([8859c17](https://github.com/chaoticgoodcomputing/flowthru/commit/8859c17197036a19d545f1f8934aed710ff76cdb))
* pipeline slicing ([a16fecc](https://github.com/chaoticgoodcomputing/flowthru/commit/a16fecc42dac9981dcfa30715ce5ee48aa4b4331))
* service-based API surface changes ([925f38d](https://github.com/chaoticgoodcomputing/flowthru/commit/925f38d4211b636799df9c4c6c44f5650b40264e))
* specify empty EFCore tables as errors ([802326c](https://github.com/chaoticgoodcomputing/flowthru/commit/802326cb256ac447eb0787bc0933af8f53bb0821))
* specify empty EFCore tables as errors ([b622aeb](https://github.com/chaoticgoodcomputing/flowthru/commit/b622aebfe8d795873774de2128d2189603987afc))
* templating process ([acba958](https://github.com/chaoticgoodcomputing/flowthru/commit/acba958e439c5ded6e94169c8a92c04d834af38f))
* testing process for template pipeline creation ([501ddae](https://github.com/chaoticgoodcomputing/flowthru/commit/501ddaedd20d92bd4ab10b7e6a56e6a3e8cb5406))


### Bug Fixes

* add dependsOn to publish target and remove explicit build command ([7b06b73](https://github.com/chaoticgoodcomputing/flowthru/commit/7b06b73ca22d0a64ef8f2b85806e30b7247f22e9))
* cancellation token interface tweaks ([97252e7](https://github.com/chaoticgoodcomputing/flowthru/commit/97252e78d9a242c71551d98e521a82d41ff7605b))
* cancellation token respect ([0d74aaf](https://github.com/chaoticgoodcomputing/flowthru/commit/0d74aaffcc5d21d16d837392cbbcb93036b2994f))
* chromium pre-download ([0a2b74c](https://github.com/chaoticgoodcomputing/flowthru/commit/0a2b74c827de505ada405d0b34ceac9c872f72c9))
* conform examples to thin CLI wrap ([96ec378](https://github.com/chaoticgoodcomputing/flowthru/commit/96ec378c1a902c539d5c80b6e28c449c5d0446fc))
* correction to template versioning script ([e16a6e0](https://github.com/chaoticgoodcomputing/flowthru/commit/e16a6e0c0b99bf12f09bed7fff7632f368349ffe))
* do not attempt to pack source generators ([0f58cb7](https://github.com/chaoticgoodcomputing/flowthru/commit/0f58cb75ce0221cfc863bfcb5279bd14599a890b))
* example projects now use source generator for schema typing ([963d11e](https://github.com/chaoticgoodcomputing/flowthru/commit/963d11e3763a42c50843ee177200e814d3d153a2))
* fix NX target in Actions ([e6ba1f1](https://github.com/chaoticgoodcomputing/flowthru/commit/e6ba1f1843041da4d914669d64a0b20451c2f274))
* internal restructure for inspectability ([c2d59e5](https://github.com/chaoticgoodcomputing/flowthru/commit/c2d59e56d8d9a3d5d2ed11baf6d9f43dc3ec7191))
* nuget deploy ([365f13e](https://github.com/chaoticgoodcomputing/flowthru/commit/365f13e141d76f218d386bbb9e4897e90b9757a3))
* nuget package restore issue (again) ([92cdd8b](https://github.com/chaoticgoodcomputing/flowthru/commit/92cdd8bec127e8b93ca8b6c7b22e3a80a765b456))
* nuget publish ([940762d](https://github.com/chaoticgoodcomputing/flowthru/commit/940762d830714997755b57cd0677a870b00b6f26))
* nuget updates ([1de6fe1](https://github.com/chaoticgoodcomputing/flowthru/commit/1de6fe169216a56d73aa30524a874a4174a7213e))
* optimizations for Chromium usage during testing ([a843068](https://github.com/chaoticgoodcomputing/flowthru/commit/a843068fd1a2a304ca2dd6f3d010e38732d3cb62))
* phantom readmes as temp for build ([9f93336](https://github.com/chaoticgoodcomputing/flowthru/commit/9f9333683e3ad957a18bd262874a7cabd644491c))
* project.json change ([aa03cb4](https://github.com/chaoticgoodcomputing/flowthru/commit/aa03cb48470aacc9c55a444eb3f56e269860e161))
* refactor kedro custom example to use proper data layout ([c84de20](https://github.com/chaoticgoodcomputing/flowthru/commit/c84de20a5c0aa45989235322145c48d042732c58))
* release ([ea23e9d](https://github.com/chaoticgoodcomputing/flowthru/commit/ea23e9d0c75e70b2d66c4a809413862a5024b11f))
* remove ghost data loading python file ([11e09a4](https://github.com/chaoticgoodcomputing/flowthru/commit/11e09a4a951aededf598634707e5e0d3be4c50eb))
* resolve CI/CD double-tap test issue ([1ad8fde](https://github.com/chaoticgoodcomputing/flowthru/commit/1ad8fde44c38448ef1872e04fc2bf84e48bffc3d))
* restructure pack pipeline ([ad783d1](https://github.com/chaoticgoodcomputing/flowthru/commit/ad783d109b0df7a299426feb796970126a832c9b))
* service changes on test fixtures ([98f6fab](https://github.com/chaoticgoodcomputing/flowthru/commit/98f6fabb03413cb46c80d149652a24e628b8f735))
* service disposal on CLI ([bf30640](https://github.com/chaoticgoodcomputing/flowthru/commit/bf306409c375534099db744561d19aa851d1df8b))
* skip EnsureSourceGeneratorBuilt target when NoBuild is true ([0974bbd](https://github.com/chaoticgoodcomputing/flowthru/commit/0974bbd1d72f122d7bfb3d1bf644758840b5cabc))
* small testing service disposal fixes ([9fbb8b3](https://github.com/chaoticgoodcomputing/flowthru/commit/9fbb8b3e24b99959888e2cf0a00b4ccfd32e2f6e))
* solution fixes ([46a14c5](https://github.com/chaoticgoodcomputing/flowthru/commit/46a14c5a0560b30fb004a6f33a3d2c4ee5b7caba))
* stale docs removed ([1d553d4](https://github.com/chaoticgoodcomputing/flowthru/commit/1d553d494bc30de7ec388f86daa1034a0baa98d2))
* tutorial docs ([d60866f](https://github.com/chaoticgoodcomputing/flowthru/commit/d60866fc23af0daf241c640fa96eec64597dd566))
* unsealed pipelineexecutionrequest ([279d6de](https://github.com/chaoticgoodcomputing/flowthru/commit/279d6dece553d99cc03599a67a5dfd34bbe795cd))


### Documentation

* anatomy of a pipeline ([51eb185](https://github.com/chaoticgoodcomputing/flowthru/commit/51eb185d2401dc19c4ad4881335caf145aff68b8))
* docs contributor guide ([62a7fec](https://github.com/chaoticgoodcomputing/flowthru/commit/62a7fec7b1e05d84131c6db58f90afa7c7072b13))
* docs start ([eedff91](https://github.com/chaoticgoodcomputing/flowthru/commit/eedff9197ad4802f1eaccea513393ca944ac1be0))
* purge pipeline slop ([2da7561](https://github.com/chaoticgoodcomputing/flowthru/commit/2da75618b97f7351ef561fe75b5a682a11586d4c))
* small docs update ([abbcaf5](https://github.com/chaoticgoodcomputing/flowthru/commit/abbcaf5c69f36f8ba3565429a0a9ceb5708c1b6d))

## [0.1.21](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.7...v0.1.21) (2026-03-06)


### Features

* allow for sync node outputs ([fe1778c](https://github.com/chaoticgoodcomputing/flowthru/commit/fe1778c8c0a41f518613d8649a4f22f749bd1e87))
* dummy pipeline template ([2afd606](https://github.com/chaoticgoodcomputing/flowthru/commit/2afd6067822fbab227ccca73feb74f19ee0b84ea))
* efcore extension ([085f8d0](https://github.com/chaoticgoodcomputing/flowthru/commit/085f8d0819d8a64417d0ba12376b24f49cd1ab70))
* improved DAG metadata output for full/active on run ([c3b98e9](https://github.com/chaoticgoodcomputing/flowthru/commit/c3b98e9dee6d5dc3bbe5c1c51890eaeb75a7bcee))
* kedro iris starter ([8859c17](https://github.com/chaoticgoodcomputing/flowthru/commit/8859c17197036a19d545f1f8934aed710ff76cdb))
* pipeline slicing ([a16fecc](https://github.com/chaoticgoodcomputing/flowthru/commit/a16fecc42dac9981dcfa30715ce5ee48aa4b4331))
* service-based API surface changes ([925f38d](https://github.com/chaoticgoodcomputing/flowthru/commit/925f38d4211b636799df9c4c6c44f5650b40264e))
* templating process ([acba958](https://github.com/chaoticgoodcomputing/flowthru/commit/acba958e439c5ded6e94169c8a92c04d834af38f))
* testing process for template pipeline creation ([501ddae](https://github.com/chaoticgoodcomputing/flowthru/commit/501ddaedd20d92bd4ab10b7e6a56e6a3e8cb5406))


### Bug Fixes

* add dependsOn to publish target and remove explicit build command ([7b06b73](https://github.com/chaoticgoodcomputing/flowthru/commit/7b06b73ca22d0a64ef8f2b85806e30b7247f22e9))
* cancellation token interface tweaks ([97252e7](https://github.com/chaoticgoodcomputing/flowthru/commit/97252e78d9a242c71551d98e521a82d41ff7605b))
* cancellation token respect ([0d74aaf](https://github.com/chaoticgoodcomputing/flowthru/commit/0d74aaffcc5d21d16d837392cbbcb93036b2994f))
* chromium pre-download ([0a2b74c](https://github.com/chaoticgoodcomputing/flowthru/commit/0a2b74c827de505ada405d0b34ceac9c872f72c9))
* conform examples to thin CLI wrap ([96ec378](https://github.com/chaoticgoodcomputing/flowthru/commit/96ec378c1a902c539d5c80b6e28c449c5d0446fc))
* correction to template versioning script ([e16a6e0](https://github.com/chaoticgoodcomputing/flowthru/commit/e16a6e0c0b99bf12f09bed7fff7632f368349ffe))
* do not attempt to pack source generators ([0f58cb7](https://github.com/chaoticgoodcomputing/flowthru/commit/0f58cb75ce0221cfc863bfcb5279bd14599a890b))
* example projects now use source generator for schema typing ([963d11e](https://github.com/chaoticgoodcomputing/flowthru/commit/963d11e3763a42c50843ee177200e814d3d153a2))
* fix NX target in Actions ([e6ba1f1](https://github.com/chaoticgoodcomputing/flowthru/commit/e6ba1f1843041da4d914669d64a0b20451c2f274))
* nuget deploy ([365f13e](https://github.com/chaoticgoodcomputing/flowthru/commit/365f13e141d76f218d386bbb9e4897e90b9757a3))
* nuget package restore issue (again) ([92cdd8b](https://github.com/chaoticgoodcomputing/flowthru/commit/92cdd8bec127e8b93ca8b6c7b22e3a80a765b456))
* nuget publish ([940762d](https://github.com/chaoticgoodcomputing/flowthru/commit/940762d830714997755b57cd0677a870b00b6f26))
* nuget updates ([1de6fe1](https://github.com/chaoticgoodcomputing/flowthru/commit/1de6fe169216a56d73aa30524a874a4174a7213e))
* optimizations for Chromium usage during testing ([a843068](https://github.com/chaoticgoodcomputing/flowthru/commit/a843068fd1a2a304ca2dd6f3d010e38732d3cb62))
* phantom readmes as temp for build ([9f93336](https://github.com/chaoticgoodcomputing/flowthru/commit/9f9333683e3ad957a18bd262874a7cabd644491c))
* project.json change ([aa03cb4](https://github.com/chaoticgoodcomputing/flowthru/commit/aa03cb48470aacc9c55a444eb3f56e269860e161))
* refactor kedro custom example to use proper data layout ([c84de20](https://github.com/chaoticgoodcomputing/flowthru/commit/c84de20a5c0aa45989235322145c48d042732c58))
* release ([ea23e9d](https://github.com/chaoticgoodcomputing/flowthru/commit/ea23e9d0c75e70b2d66c4a809413862a5024b11f))
* remove ghost data loading python file ([11e09a4](https://github.com/chaoticgoodcomputing/flowthru/commit/11e09a4a951aededf598634707e5e0d3be4c50eb))
* resolve CI/CD double-tap test issue ([1ad8fde](https://github.com/chaoticgoodcomputing/flowthru/commit/1ad8fde44c38448ef1872e04fc2bf84e48bffc3d))
* service changes on test fixtures ([98f6fab](https://github.com/chaoticgoodcomputing/flowthru/commit/98f6fabb03413cb46c80d149652a24e628b8f735))
* service disposal on CLI ([bf30640](https://github.com/chaoticgoodcomputing/flowthru/commit/bf306409c375534099db744561d19aa851d1df8b))
* skip EnsureSourceGeneratorBuilt target when NoBuild is true ([0974bbd](https://github.com/chaoticgoodcomputing/flowthru/commit/0974bbd1d72f122d7bfb3d1bf644758840b5cabc))
* small testing service disposal fixes ([9fbb8b3](https://github.com/chaoticgoodcomputing/flowthru/commit/9fbb8b3e24b99959888e2cf0a00b4ccfd32e2f6e))
* solution fixes ([46a14c5](https://github.com/chaoticgoodcomputing/flowthru/commit/46a14c5a0560b30fb004a6f33a3d2c4ee5b7caba))
* stale docs removed ([1d553d4](https://github.com/chaoticgoodcomputing/flowthru/commit/1d553d494bc30de7ec388f86daa1034a0baa98d2))
* tutorial docs ([d60866f](https://github.com/chaoticgoodcomputing/flowthru/commit/d60866fc23af0daf241c640fa96eec64597dd566))
* unsealed pipelineexecutionrequest ([279d6de](https://github.com/chaoticgoodcomputing/flowthru/commit/279d6dece553d99cc03599a67a5dfd34bbe795cd))


### Documentation

* anatomy of a pipeline ([51eb185](https://github.com/chaoticgoodcomputing/flowthru/commit/51eb185d2401dc19c4ad4881335caf145aff68b8))
* docs contributor guide ([62a7fec](https://github.com/chaoticgoodcomputing/flowthru/commit/62a7fec7b1e05d84131c6db58f90afa7c7072b13))
* docs start ([eedff91](https://github.com/chaoticgoodcomputing/flowthru/commit/eedff9197ad4802f1eaccea513393ca944ac1be0))
* purge pipeline slop ([2da7561](https://github.com/chaoticgoodcomputing/flowthru/commit/2da75618b97f7351ef561fe75b5a682a11586d4c))
* small docs update ([abbcaf5](https://github.com/chaoticgoodcomputing/flowthru/commit/abbcaf5c69f36f8ba3565429a0a9ceb5708c1b6d))

## [0.1.20](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.7...v0.1.20) (2026-03-06)


### Features

* allow for sync node outputs ([fe1778c](https://github.com/chaoticgoodcomputing/flowthru/commit/fe1778c8c0a41f518613d8649a4f22f749bd1e87))
* dummy pipeline template ([2afd606](https://github.com/chaoticgoodcomputing/flowthru/commit/2afd6067822fbab227ccca73feb74f19ee0b84ea))
* efcore extension ([085f8d0](https://github.com/chaoticgoodcomputing/flowthru/commit/085f8d0819d8a64417d0ba12376b24f49cd1ab70))
* improved DAG metadata output for full/active on run ([c3b98e9](https://github.com/chaoticgoodcomputing/flowthru/commit/c3b98e9dee6d5dc3bbe5c1c51890eaeb75a7bcee))
* kedro iris starter ([8859c17](https://github.com/chaoticgoodcomputing/flowthru/commit/8859c17197036a19d545f1f8934aed710ff76cdb))
* pipeline slicing ([a16fecc](https://github.com/chaoticgoodcomputing/flowthru/commit/a16fecc42dac9981dcfa30715ce5ee48aa4b4331))
* service-based API surface changes ([925f38d](https://github.com/chaoticgoodcomputing/flowthru/commit/925f38d4211b636799df9c4c6c44f5650b40264e))
* templating process ([acba958](https://github.com/chaoticgoodcomputing/flowthru/commit/acba958e439c5ded6e94169c8a92c04d834af38f))
* testing process for template pipeline creation ([501ddae](https://github.com/chaoticgoodcomputing/flowthru/commit/501ddaedd20d92bd4ab10b7e6a56e6a3e8cb5406))


### Bug Fixes

* add dependsOn to publish target and remove explicit build command ([7b06b73](https://github.com/chaoticgoodcomputing/flowthru/commit/7b06b73ca22d0a64ef8f2b85806e30b7247f22e9))
* cancellation token interface tweaks ([97252e7](https://github.com/chaoticgoodcomputing/flowthru/commit/97252e78d9a242c71551d98e521a82d41ff7605b))
* cancellation token respect ([0d74aaf](https://github.com/chaoticgoodcomputing/flowthru/commit/0d74aaffcc5d21d16d837392cbbcb93036b2994f))
* chromium pre-download ([0a2b74c](https://github.com/chaoticgoodcomputing/flowthru/commit/0a2b74c827de505ada405d0b34ceac9c872f72c9))
* conform examples to thin CLI wrap ([96ec378](https://github.com/chaoticgoodcomputing/flowthru/commit/96ec378c1a902c539d5c80b6e28c449c5d0446fc))
* correction to template versioning script ([e16a6e0](https://github.com/chaoticgoodcomputing/flowthru/commit/e16a6e0c0b99bf12f09bed7fff7632f368349ffe))
* do not attempt to pack source generators ([0f58cb7](https://github.com/chaoticgoodcomputing/flowthru/commit/0f58cb75ce0221cfc863bfcb5279bd14599a890b))
* example projects now use source generator for schema typing ([963d11e](https://github.com/chaoticgoodcomputing/flowthru/commit/963d11e3763a42c50843ee177200e814d3d153a2))
* fix NX target in Actions ([e6ba1f1](https://github.com/chaoticgoodcomputing/flowthru/commit/e6ba1f1843041da4d914669d64a0b20451c2f274))
* nuget deploy ([365f13e](https://github.com/chaoticgoodcomputing/flowthru/commit/365f13e141d76f218d386bbb9e4897e90b9757a3))
* nuget publish ([940762d](https://github.com/chaoticgoodcomputing/flowthru/commit/940762d830714997755b57cd0677a870b00b6f26))
* nuget updates ([1de6fe1](https://github.com/chaoticgoodcomputing/flowthru/commit/1de6fe169216a56d73aa30524a874a4174a7213e))
* optimizations for Chromium usage during testing ([a843068](https://github.com/chaoticgoodcomputing/flowthru/commit/a843068fd1a2a304ca2dd6f3d010e38732d3cb62))
* phantom readmes as temp for build ([9f93336](https://github.com/chaoticgoodcomputing/flowthru/commit/9f9333683e3ad957a18bd262874a7cabd644491c))
* project.json change ([aa03cb4](https://github.com/chaoticgoodcomputing/flowthru/commit/aa03cb48470aacc9c55a444eb3f56e269860e161))
* refactor kedro custom example to use proper data layout ([c84de20](https://github.com/chaoticgoodcomputing/flowthru/commit/c84de20a5c0aa45989235322145c48d042732c58))
* release ([ea23e9d](https://github.com/chaoticgoodcomputing/flowthru/commit/ea23e9d0c75e70b2d66c4a809413862a5024b11f))
* remove ghost data loading python file ([11e09a4](https://github.com/chaoticgoodcomputing/flowthru/commit/11e09a4a951aededf598634707e5e0d3be4c50eb))
* resolve CI/CD double-tap test issue ([1ad8fde](https://github.com/chaoticgoodcomputing/flowthru/commit/1ad8fde44c38448ef1872e04fc2bf84e48bffc3d))
* service changes on test fixtures ([98f6fab](https://github.com/chaoticgoodcomputing/flowthru/commit/98f6fabb03413cb46c80d149652a24e628b8f735))
* service disposal on CLI ([bf30640](https://github.com/chaoticgoodcomputing/flowthru/commit/bf306409c375534099db744561d19aa851d1df8b))
* skip EnsureSourceGeneratorBuilt target when NoBuild is true ([0974bbd](https://github.com/chaoticgoodcomputing/flowthru/commit/0974bbd1d72f122d7bfb3d1bf644758840b5cabc))
* small testing service disposal fixes ([9fbb8b3](https://github.com/chaoticgoodcomputing/flowthru/commit/9fbb8b3e24b99959888e2cf0a00b4ccfd32e2f6e))
* solution fixes ([46a14c5](https://github.com/chaoticgoodcomputing/flowthru/commit/46a14c5a0560b30fb004a6f33a3d2c4ee5b7caba))
* stale docs removed ([1d553d4](https://github.com/chaoticgoodcomputing/flowthru/commit/1d553d494bc30de7ec388f86daa1034a0baa98d2))
* tutorial docs ([d60866f](https://github.com/chaoticgoodcomputing/flowthru/commit/d60866fc23af0daf241c640fa96eec64597dd566))
* unsealed pipelineexecutionrequest ([279d6de](https://github.com/chaoticgoodcomputing/flowthru/commit/279d6dece553d99cc03599a67a5dfd34bbe795cd))


### Documentation

* anatomy of a pipeline ([51eb185](https://github.com/chaoticgoodcomputing/flowthru/commit/51eb185d2401dc19c4ad4881335caf145aff68b8))
* docs contributor guide ([62a7fec](https://github.com/chaoticgoodcomputing/flowthru/commit/62a7fec7b1e05d84131c6db58f90afa7c7072b13))
* docs start ([eedff91](https://github.com/chaoticgoodcomputing/flowthru/commit/eedff9197ad4802f1eaccea513393ca944ac1be0))
* purge pipeline slop ([2da7561](https://github.com/chaoticgoodcomputing/flowthru/commit/2da75618b97f7351ef561fe75b5a682a11586d4c))
* small docs update ([abbcaf5](https://github.com/chaoticgoodcomputing/flowthru/commit/abbcaf5c69f36f8ba3565429a0a9ceb5708c1b6d))

## [0.1.19](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.16...v0.1.19) (2026-03-05)


### Features

* improved DAG metadata output for full/active on run ([2400eba](https://github.com/chaoticgoodcomputing/flowthru/commit/2400eba5fd15657aa89c13162d614a8e926167e9))


### Bug Fixes

* cancellation token interface tweaks ([bb30bb2](https://github.com/chaoticgoodcomputing/flowthru/commit/bb30bb20b7257ecd0bfd542fec5f849aa2212f70))
* cancellation token respect ([41502c0](https://github.com/chaoticgoodcomputing/flowthru/commit/41502c08641a20ff5ba3808d98fdd85b8ec87d8a))
* nuget deploy ([15166b6](https://github.com/chaoticgoodcomputing/flowthru/commit/15166b6f737b8a6112c1c6e95c9acb3a224c08af))
* nuget updates ([19fc21c](https://github.com/chaoticgoodcomputing/flowthru/commit/19fc21c8fac4e40249ea0c4d1a533a05bd13cbe4))
* project.json change ([1d428e2](https://github.com/chaoticgoodcomputing/flowthru/commit/1d428e20e94f87ea0064d647120be4ad60002ec9))

## [0.1.18](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.16...v0.1.18) (2026-03-05)


### Features

* improved DAG metadata output for full/active on run ([2400eba](https://github.com/chaoticgoodcomputing/flowthru/commit/2400eba5fd15657aa89c13162d614a8e926167e9))


### Bug Fixes

* cancellation token interface tweaks ([bb30bb2](https://github.com/chaoticgoodcomputing/flowthru/commit/bb30bb20b7257ecd0bfd542fec5f849aa2212f70))
* cancellation token respect ([41502c0](https://github.com/chaoticgoodcomputing/flowthru/commit/41502c08641a20ff5ba3808d98fdd85b8ec87d8a))
* nuget deploy ([15166b6](https://github.com/chaoticgoodcomputing/flowthru/commit/15166b6f737b8a6112c1c6e95c9acb3a224c08af))
* nuget updates ([19fc21c](https://github.com/chaoticgoodcomputing/flowthru/commit/19fc21c8fac4e40249ea0c4d1a533a05bd13cbe4))

## [0.1.17](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.16...v0.1.17) (2026-03-05)


### Features

* improved DAG metadata output for full/active on run ([2400eba](https://github.com/chaoticgoodcomputing/flowthru/commit/2400eba5fd15657aa89c13162d614a8e926167e9))


### Bug Fixes

* nuget updates ([19fc21c](https://github.com/chaoticgoodcomputing/flowthru/commit/19fc21c8fac4e40249ea0c4d1a533a05bd13cbe4))

## [0.1.16](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.15...v0.1.16) (2026-03-05)


### Features

* allow for sync node outputs ([d82e2a0](https://github.com/chaoticgoodcomputing/flowthru/commit/d82e2a0719a51e3cc211cd29fd86b63039c8e2e1))
* dummy pipeline template ([01b214e](https://github.com/chaoticgoodcomputing/flowthru/commit/01b214ed6e5e19f82942551fbec6893806e552c4))
* efcore extension ([cb0f856](https://github.com/chaoticgoodcomputing/flowthru/commit/cb0f856d83e71854197f5df49aa97f3c04a73c2c))
* pipeline slicing ([f846c52](https://github.com/chaoticgoodcomputing/flowthru/commit/f846c52ddf571ab54965dae6c3f913dc2af719fa))


### Bug Fixes

* chromium pre-download ([b71f701](https://github.com/chaoticgoodcomputing/flowthru/commit/b71f7013bdf4434c192122c46ec5c85982ae01d7))
* optimizations for Chromium usage during testing ([cb27453](https://github.com/chaoticgoodcomputing/flowthru/commit/cb274538cbfcce381fc0b101e4c2fd4ea7cd0c79))
* resolve CI/CD double-tap test issue ([e50a297](https://github.com/chaoticgoodcomputing/flowthru/commit/e50a297645262e7cf1d385b906a52564ff9a07d8))
* service changes on test fixtures ([e66bddd](https://github.com/chaoticgoodcomputing/flowthru/commit/e66bddde01799351e8099b1d26ad42a8c9cc65d6))
* solution fixes ([8b405e3](https://github.com/chaoticgoodcomputing/flowthru/commit/8b405e37b0c6d6315144f07323b417bb267ff219))
* tutorial docs ([082d4a8](https://github.com/chaoticgoodcomputing/flowthru/commit/082d4a8a36341e4fdf94b9775cae0f27b06bbfb1))


### Documentation

* anatomy of a pipeline ([d306e96](https://github.com/chaoticgoodcomputing/flowthru/commit/d306e966393fa9141cd3cc561dc7caaf631af0dd))
* purge pipeline slop ([0644b1f](https://github.com/chaoticgoodcomputing/flowthru/commit/0644b1f0c20f6ec83f2f36cf6bf2b801a2621ccb))
* small docs update ([1f8a225](https://github.com/chaoticgoodcomputing/flowthru/commit/1f8a22515c525dfa542701b3fd8d2aa6989ac95e))

## [0.1.15](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.14...v0.1.15) (2026-03-02)


### Bug Fixes

* remove ghost data loading python file ([ee11797](https://github.com/chaoticgoodcomputing/flowthru/commit/ee117975765415184c362503458dddb36eb9d417))
* service disposal on CLI ([989622e](https://github.com/chaoticgoodcomputing/flowthru/commit/989622ee123313aece2fbbc293adbea3035a0b4e))
* small testing service disposal fixes ([3b31609](https://github.com/chaoticgoodcomputing/flowthru/commit/3b3160929417c20ce2b672e26d94312b2f422041))

## [0.1.14](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.12...v0.1.14) (2026-02-28)


### Features

* kedro iris starter ([ccfbaa8](https://github.com/chaoticgoodcomputing/flowthru/commit/ccfbaa89541ee13dcd4170b92e1538e31eccf032))
* templating process ([022fc1f](https://github.com/chaoticgoodcomputing/flowthru/commit/022fc1f1567352171198e2283a358ceeefaa0c3c))
* testing process for template pipeline creation ([c4714cc](https://github.com/chaoticgoodcomputing/flowthru/commit/c4714ccdafec78ee2091cb233addefea2e827edc))


### Bug Fixes

* correction to template versioning script ([82b4bc1](https://github.com/chaoticgoodcomputing/flowthru/commit/82b4bc1a23930f8aa480920768d6fa23680e7b91))
* fix NX target in Actions ([e84ea34](https://github.com/chaoticgoodcomputing/flowthru/commit/e84ea34980872f432a930db0fba34bf4d8afbd76))


### Documentation

* docs contributor guide ([ac6cc03](https://github.com/chaoticgoodcomputing/flowthru/commit/ac6cc035dc96da3180e6622375d68bb6ae7146b5))
* docs start ([c7fa7c9](https://github.com/chaoticgoodcomputing/flowthru/commit/c7fa7c97db4d3e53f2f618369dec8c72a495f03f))

## [0.1.13](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.12...v0.1.13) (2026-02-28)


### Features

* kedro iris starter ([ccfbaa8](https://github.com/chaoticgoodcomputing/flowthru/commit/ccfbaa89541ee13dcd4170b92e1538e31eccf032))
* templating process ([022fc1f](https://github.com/chaoticgoodcomputing/flowthru/commit/022fc1f1567352171198e2283a358ceeefaa0c3c))
* testing process for template pipeline creation ([c4714cc](https://github.com/chaoticgoodcomputing/flowthru/commit/c4714ccdafec78ee2091cb233addefea2e827edc))


### Bug Fixes

* fix NX target in Actions ([e84ea34](https://github.com/chaoticgoodcomputing/flowthru/commit/e84ea34980872f432a930db0fba34bf4d8afbd76))


### Documentation

* docs contributor guide ([ac6cc03](https://github.com/chaoticgoodcomputing/flowthru/commit/ac6cc035dc96da3180e6622375d68bb6ae7146b5))
* docs start ([c7fa7c9](https://github.com/chaoticgoodcomputing/flowthru/commit/c7fa7c97db4d3e53f2f618369dec8c72a495f03f))

## [0.1.12](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.11...v0.1.12) (2026-02-26)


### Bug Fixes

* conform examples to thin CLI wrap ([8a1669d](https://github.com/chaoticgoodcomputing/flowthru/commit/8a1669de3ee8fab2b8606462b7a78a4f4948986a))
* phantom readmes as temp for build ([64cddf0](https://github.com/chaoticgoodcomputing/flowthru/commit/64cddf0d7d233e0515089909e8b1a6d8de09bf71))
* refactor kedro custom example to use proper data layout ([48d24a4](https://github.com/chaoticgoodcomputing/flowthru/commit/48d24a477dd263bff60410afef59598baaa8847a))
* release ([b89b915](https://github.com/chaoticgoodcomputing/flowthru/commit/b89b915ca485f24a32dfbed0d8f6773867cb3292))
* stale docs removed ([64efe3d](https://github.com/chaoticgoodcomputing/flowthru/commit/64efe3d6a1308d0a9d65b9918a6b87a942e2a076))
* unsealed pipelineexecutionrequest ([cbc2331](https://github.com/chaoticgoodcomputing/flowthru/commit/cbc2331a7d0e2e9f4290ce9f76f4fb5ca252d956))

## [0.1.11](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.10...v0.1.11) (2026-02-21)


### Features

* service-based API surface changes ([8943c9d](https://github.com/chaoticgoodcomputing/flowthru/commit/8943c9d6a6fcf6960e868545561b15781211d121))

## [0.1.10](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.7...v0.1.10) (2026-02-20)


### Bug Fixes

* add dependsOn to publish target and remove explicit build command ([c76adab](https://github.com/chaoticgoodcomputing/flowthru/commit/c76adab1bc592c6f09d09f1898ad130f31baa18e))
* example projects now use source generator for schema typing ([963d11e](https://github.com/chaoticgoodcomputing/flowthru/commit/963d11e3763a42c50843ee177200e814d3d153a2))
* nuget publish ([eacbbc9](https://github.com/chaoticgoodcomputing/flowthru/commit/eacbbc966a76500613b1eb3ba4905581aec0653a))
* skip EnsureSourceGeneratorBuilt target when NoBuild is true ([e1fe9ad](https://github.com/chaoticgoodcomputing/flowthru/commit/e1fe9adb6da42cd81d6f55711c354edd80daa35c))

## [0.1.9](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.7...v0.1.9) (2026-02-20)


### Bug Fixes

* example projects now use source generator for schema typing ([963d11e](https://github.com/chaoticgoodcomputing/flowthru/commit/963d11e3763a42c50843ee177200e814d3d153a2))
* nuget publish ([eacbbc9](https://github.com/chaoticgoodcomputing/flowthru/commit/eacbbc966a76500613b1eb3ba4905581aec0653a))

## [0.1.8](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.7...v0.1.8) (2026-02-20)


### Bug Fixes

* example projects now use source generator for schema typing ([963d11e](https://github.com/chaoticgoodcomputing/flowthru/commit/963d11e3763a42c50843ee177200e814d3d153a2))

## [0.1.7](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.6...v0.1.7) (2026-02-20)


### Bug Fixes

* nx-dotnet/dotnet setup order fix on action ([a3bc222](https://github.com/chaoticgoodcomputing/flowthru/commit/a3bc222e8b62bd991aae463a37c83ca96266f5b5))
* purge retaildata from test, sln records ([db63b23](https://github.com/chaoticgoodcomputing/flowthru/commit/db63b23c2538e9823b87f282a82b009baa5f9969))
* purge retaildata test ([9ba0376](https://github.com/chaoticgoodcomputing/flowthru/commit/9ba037690978ee38c4696ac52291de09b3b44500))
* remove languageext v5 upstream dep ([21b7554](https://github.com/chaoticgoodcomputing/flowthru/commit/21b7554ed36099760c09f066f1a24976d583c3f0))
* remove large data files that cause clone death ([9c8018f](https://github.com/chaoticgoodcomputing/flowthru/commit/9c8018f90a6807ed89a4e3cc78bcf2ec012894bc))
* remove unit test for discovery count ([b451f6d](https://github.com/chaoticgoodcomputing/flowthru/commit/b451f6d233e3b4cce53f53f3b4fc73ed04d609a5))

## [0.1.6](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.5...v0.1.6) (2026-01-09)


### Bug Fixes

* multi-package static factory pattern for catalogentries ([b79370e](https://github.com/chaoticgoodcomputing/flowthru/commit/b79370e8d3c6beaaf92612ddbc59ad4504de20e6))

## [0.1.5](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.4...v0.1.5) (2026-01-09)


### Bug Fixes

* consistent naming for catalog entry extensions in additional nuget packages ([ae2d97b](https://github.com/chaoticgoodcomputing/flowthru/commit/ae2d97b2e988c1ccd068f194944420a62806fea6))

## [0.1.4](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.3...v0.1.4) (2025-12-28)


### Bug Fixes

* sync flowthru package versions across all packages ([f739025](https://github.com/chaoticgoodcomputing/flowthru/commit/f739025b398605a93a038b4955faaa6a12330cd6))

## [0.1.3](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.2...v0.1.3) (2025-12-28)


### Features

* upload ML and ML.NET flowthru extensions as separate packages ([9898bc5](https://github.com/chaoticgoodcomputing/flowthru/commit/9898bc5a953da966f6aadd1e2ac9d97d125c5f94))

## [0.1.2](https://github.com/chaoticgoodcomputing/flowthru/compare/v0.1.1...v0.1.2) (2025-12-26)


### Bug Fixes

* split up CI/CD task into test and release ([380e594](https://github.com/chaoticgoodcomputing/flowthru/commit/380e59438abd7291b3fe6a5078fc203bd3635196))

## 0.1.1 (2025-12-26)


### Features

* ability to dry-run for preflight analysis ([fe61f51](https://github.com/chaoticgoodcomputing/flowthru/commit/fe61f516856774f9b827bca3023b4d81127360da))
* add dataset-datatype constraints to disallow nested schemas on data storage types that do not support nesting/non-primitive types ([a0609be](https://github.com/chaoticgoodcomputing/flowthru/commit/a0609be33daf48e96dcbcdd5e2895e627de4a9d8))
* add new MTG atlas example project ([8bc315c](https://github.com/chaoticgoodcomputing/flowthru/commit/8bc315c510359d6b13dde25ad3402f68a77182bb))
* additional comparison pipeline ([2bae1f4](https://github.com/chaoticgoodcomputing/flowthru/commit/2bae1f4bbd48c5c7d9a560f6a8a4348f8eb4d738))
* allow for nodata (unit) node input and ouput ([3c7874e](https://github.com/chaoticgoodcomputing/flowthru/commit/3c7874ee066bdd6e4bc4def84faf8bbeadfc06ff))
* allow plaintext description on pipeline nodes ([83fd041](https://github.com/chaoticgoodcomputing/flowthru/commit/83fd041ca552237f09d0b66afab8af456424b720))
* allow schemas to have required members ([31dc519](https://github.com/chaoticgoodcomputing/flowthru/commit/31dc5192da56f700def0c502d242f29768c1775e))
* begin testing framework ([074f37e](https://github.com/chaoticgoodcomputing/flowthru/commit/074f37ed07b63948fadfa6219f00e7f269ae2d47))
* catalog-level definition of inspection levels ([c6ef393](https://github.com/chaoticgoodcomputing/flowthru/commit/c6ef393e23d2916e28b353246c9b0e1fbe945b8c))
* configuration options for metadata providers ([4eb2596](https://github.com/chaoticgoodcomputing/flowthru/commit/4eb2596ddab58bb7ae45ef1a55cd9fbc808ac265))
* consolidate setup into FlowthruApplication builder, migrate critical code from test-flights to library code ([1fbc156](https://github.com/chaoticgoodcomputing/flowthru/commit/1fbc156ea880362fecedf7cafb578679b0e34409))
* create centralized SerializedLabel anno for universal label serialization ([a6ca4e1](https://github.com/chaoticgoodcomputing/flowthru/commit/a6ca4e11c15f4f0522f540f27c88c33fd8671ed3))
* create oracle text full/partial embedding dataset ([8ea8e29](https://github.com/chaoticgoodcomputing/flowthru/commit/8ea8e2946c70216da02bf0b7fdeabe3091631b11))
* custom ratchet testing architecture ([b9ce539](https://github.com/chaoticgoodcomputing/flowthru/commit/b9ce5390bbfa4184badb29ef5014f6b2cc5b7ea8))
* embedding pipeline example ([e0d5276](https://github.com/chaoticgoodcomputing/flowthru/commit/e0d5276e538f0607d572d1066ac45e24be330981))
* enum serialization annotations ([a3eb127](https://github.com/chaoticgoodcomputing/flowthru/commit/a3eb1272c793bab51039f60c22c861b76d9491a5))
* flexible & extensible catalogentries ([e676bc1](https://github.com/chaoticgoodcomputing/flowthru/commit/e676bc12c1720a29b101cc7106915fc4a55145f5))
* force increment change ([06d3522](https://github.com/chaoticgoodcomputing/flowthru/commit/06d3522b3c2d90ab371cb80aeb5c4c7cb98559e8))
* functional ml.net wrapper start ([958b29a](https://github.com/chaoticgoodcomputing/flowthru/commit/958b29a82a3c10730731a8f55feb47023c802af8))
* further mast coverage ([b276d6c](https://github.com/chaoticgoodcomputing/flowthru/commit/b276d6c4e77d6c95674812e32ae48ad3a731cf03))
* generic file catalog entry ([e9794aa](https://github.com/chaoticgoodcomputing/flowthru/commit/e9794aac2f0fb0bf7f48fe7f47aaa78686f64ea5))
* initial library setup ([e1312a3](https://github.com/chaoticgoodcomputing/flowthru/commit/e1312a3332453dbeea26057ba1e5881697a05f90))
* internal umap timing reports ([7f79ba4](https://github.com/chaoticgoodcomputing/flowthru/commit/7f79ba49f3a2fac2507e8c1d306ae2ae9c52bc2c))
* json data catalog implementation ([0918226](https://github.com/chaoticgoodcomputing/flowthru/commit/0918226b2fc435fe06210fb69997df71c2aba5db))
* magic AST ([94b4d99](https://github.com/chaoticgoodcomputing/flowthru/commit/94b4d99a2f2cb0997b7966b05ce9c01c44185645))
* magic atlas accurate umap ([488b81c](https://github.com/chaoticgoodcomputing/flowthru/commit/488b81c6ae11d46e18be226de0ead44d1ffe78ef))
* magic atlas embedding distribution analysis ([3871d2d](https://github.com/chaoticgoodcomputing/flowthru/commit/3871d2dc1f9e54f316a3b41b868c2533f394c2ce))
* magicatlas k-means clustering analytics ([e1f756d](https://github.com/chaoticgoodcomputing/flowthru/commit/e1f756df2441f9d448506d7c88167bc77f445ba7))
* magicatlas k-means clustering analytics ([cebd25c](https://github.com/chaoticgoodcomputing/flowthru/commit/cebd25c9133a6834a9cb6668f61be3b6a02b0f94))
* mast error code system, superpower install ([4578f93](https://github.com/chaoticgoodcomputing/flowthru/commit/4578f931e312cea92a2e88f930d6c4640d22be34))
* mast revamp, unit tests ([7fb7611](https://github.com/chaoticgoodcomputing/flowthru/commit/7fb7611b19ce84153294c7c094ac7d36911a0d1d))
* mast testing, ast ([55c632c](https://github.com/chaoticgoodcomputing/flowthru/commit/55c632c605535488bf63761f362ee62a2309b26c))
* metadata analysis in JSON and Mermaid form ([ce56eae](https://github.com/chaoticgoodcomputing/flowthru/commit/ce56eae2f27b302e9ff5a28a9f3286ee3a71a69a))
* move x-validate to data science portion to spice dag ([c9523aa](https://github.com/chaoticgoodcomputing/flowthru/commit/c9523aaa59444be894f4a88a753e888425951340))
* nuget publish action flow ([71c9e49](https://github.com/chaoticgoodcomputing/flowthru/commit/71c9e49c328c700c27864fecf5648b3fd1d93998))
* pca clustering, pipeline ([b806414](https://github.com/chaoticgoodcomputing/flowthru/commit/b80641489743693dd7ced049b693be812e48a7b5))
* pipeline builder addnode overloads ([a619aeb](https://github.com/chaoticgoodcomputing/flowthru/commit/a619aeb3b8778f0202e4ef6dbebb6faa0db9acbf))
* pure kedro spaceflights example ([cc5b8ac](https://github.com/chaoticgoodcomputing/flowthru/commit/cc5b8ac9d72b4d963ce637dd65b3548a035c9200))
* required parameter support for schemas ([ac9aec1](https://github.com/chaoticgoodcomputing/flowthru/commit/ac9aec1f10a9aa6ed4a2b02ab9bc431955d78bde))
* retail data example ([ecfdcda](https://github.com/chaoticgoodcomputing/flowthru/commit/ecfdcdafc60c5ef551a2aba2b62456b1923d9c52))
* run all pipelines as unified dag ([68da6ab](https://github.com/chaoticgoodcomputing/flowthru/commit/68da6abfae0e48c8c3da8d9615476d03165ee65b))
* scryfall card processing ([79aa48b](https://github.com/chaoticgoodcomputing/flowthru/commit/79aa48be50fabe2166e4243b056aa871c6d2ce70))
* simplify node pipeline registration type param requirements to remove redundant information ([69efa58](https://github.com/chaoticgoodcomputing/flowthru/commit/69efa58330024f746e5dcc752f5b07a3b9ac2f79))
* sparse matrix optimizations ([ebd6988](https://github.com/chaoticgoodcomputing/flowthru/commit/ebd6988382ee4a8898fae98cb197f4ed9fcb12c7))
* starter umap comparison tests ([8dbc537](https://github.com/chaoticgoodcomputing/flowthru/commit/8dbc5372db126f171f0ae773fc83e7855e81ccdd))
* strategized umap ([c69eb27](https://github.com/chaoticgoodcomputing/flowthru/commit/c69eb271480deb1859001266cfc473e1eb79825a))
* tiebreaking jiggle on atlas umap, to break up single-value columns ([5bb4522](https://github.com/chaoticgoodcomputing/flowthru/commit/5bb4522de1a5d3e0391b8b9f830dc5b79c152c9f))
* umap first stab ([50f0552](https://github.com/chaoticgoodcomputing/flowthru/commit/50f05529c4dbbb2b0a7a232a5afeb7c57b8c80f0))
* umap graph init and gradiant speedups ([71dfb07](https://github.com/chaoticgoodcomputing/flowthru/commit/71dfb0709015546dca542a5d81f43010ae39fcfa))
* umap optimizations ([d51477d](https://github.com/chaoticgoodcomputing/flowthru/commit/d51477d71bd97f7714aae6eb7226bb12bb282347))
* umap optimizations, parallelization ([eaa2418](https://github.com/chaoticgoodcomputing/flowthru/commit/eaa2418dee8eddec1d15af56f9a4f1b8daa79ebf))
* umap opts, applied to magic atlas ([d910e11](https://github.com/chaoticgoodcomputing/flowthru/commit/d910e1125c186caf650ad6365a59fca56dfe393c))
* use verify for ratchet-style testing ([0ccea9f](https://github.com/chaoticgoodcomputing/flowthru/commit/0ccea9f74ba44523ab47ff3dda475b5f4f84bac1))
* vscode snippets ([1aca658](https://github.com/chaoticgoodcomputing/flowthru/commit/1aca65878abd705cd3badb77e788220706efe896))


### Bug Fixes

* add datasets docs structure and initial kedro data ([f787cc6](https://github.com/chaoticgoodcomputing/flowthru/commit/f787cc6560e4f9da9cd25a445773191c0b6713ce))
* add missing assertion in test method ([ed5f3f1](https://github.com/chaoticgoodcomputing/flowthru/commit/ed5f3f1c0dbbb37b03af34d59dccf37e0dee9619))
* add missing curly in tests ([f161ce5](https://github.com/chaoticgoodcomputing/flowthru/commit/f161ce5dafc57938dddb0423e2beabdabe3dea9b))
* add retail data example to solution ([7aa36f2](https://github.com/chaoticgoodcomputing/flowthru/commit/7aa36f217ce2067f75dc17cab690bcce4b839762))
* add self-reference graph construction tests ([3a53d79](https://github.com/chaoticgoodcomputing/flowthru/commit/3a53d79ae16a93fdacd420002cf9aac1150efe57))
* allow CI workflow to run when called by release workflow ([5d5cf69](https://github.com/chaoticgoodcomputing/flowthru/commit/5d5cf697ae7d4a6e5f7a68a8a234e524ef7d4c47))
* better mast reporting ([9791efd](https://github.com/chaoticgoodcomputing/flowthru/commit/9791efd0b13e6197e1ec3addb3a88b39cba7f81a))
* configure Chromium for CI environment ([43907d5](https://github.com/chaoticgoodcomputing/flowthru/commit/43907d5c14813f3b1847f458d0b85d52bdd92234))
* consolidate CI and release into single workflow ([42ea370](https://github.com/chaoticgoodcomputing/flowthru/commit/42ea37079ca067d470a2e258ab8e9c5f3ef64df4))
* correct baseline UMAP implementation ([061d31b](https://github.com/chaoticgoodcomputing/flowthru/commit/061d31b4df182a28cb3926672c4137a20c89e014))
* fix compilation in atlas umap ([82d85d4](https://github.com/chaoticgoodcomputing/flowthru/commit/82d85d430ced5f53939e60663c7824eab8453754))
* fix data io directory paths, catalog ([cc4f246](https://github.com/chaoticgoodcomputing/flowthru/commit/cc4f246cb6be495ce5e16dd532ba7f472abe4f86))
* fix json (de)serial for nested dict ([403a9d1](https://github.com/chaoticgoodcomputing/flowthru/commit/403a9d1ea78af9afa964c8ad377cf5a1cdbd6f03))
* fix parquet deserialization of enum types ([6df3267](https://github.com/chaoticgoodcomputing/flowthru/commit/6df3267eec7d1fbeec4b8cdd7656711fdf868066))
* include Kedro reference data for Spaceflights.Custom ([67474fa](https://github.com/chaoticgoodcomputing/flowthru/commit/67474fa7b493352d763b2de6e60222ef4af513c2))
* include kedro source data, include notice for license ([9a65834](https://github.com/chaoticgoodcomputing/flowthru/commit/9a658343414b23afe1fc43904af00ae36abaa25a))
* mast cost processing ([0324b23](https://github.com/chaoticgoodcomputing/flowthru/commit/0324b230f928f7e9078491f6b19f5b60809c28df))
* match ml.next namespaces with ml.net ([75d782c](https://github.com/chaoticgoodcomputing/flowthru/commit/75d782c2a3f67ac82d04a0c4875e6fe15da93b8e))
* minor updates ([32445d5](https://github.com/chaoticgoodcomputing/flowthru/commit/32445d5f3c47a5cfda3c1ef72ec3d553fa05d64c))
* ml.next test singlethreading to avoid RNG race condition ([8a85030](https://github.com/chaoticgoodcomputing/flowthru/commit/8a85030f58fb46cd5e5c606286e6e7d9bb40a5ad))
* move-away from phantom types within UMAP metrics ([c5441a1](https://github.com/chaoticgoodcomputing/flowthru/commit/c5441a17136793ba647901468cfa526890a811ec))
* parquet load issues ([7119849](https://github.com/chaoticgoodcomputing/flowthru/commit/7119849bd4236c3bc6fcb93ec97277716aaec326))
* parquet loading tactics updated to correct nulls ([4130509](https://github.com/chaoticgoodcomputing/flowthru/commit/4130509ba1d50ebfce674c69755f23339520619a))
* remove columnname ([a490de0](https://github.com/chaoticgoodcomputing/flowthru/commit/a490de0b4f65aa1ffd2964ff9784d67bf2b4ec35))
* remove deprecated alpha libraries ([df73c62](https://github.com/chaoticgoodcomputing/flowthru/commit/df73c62523039a5f8aa3e9c0ddd0fd1b9b445b53))
* remove side effects from image render nodes ([5fce6f5](https://github.com/chaoticgoodcomputing/flowthru/commit/5fce6f596dd4934833be91c0327a399b2f2f9ed3))
* resolve API surface areas between MagicAtlas->MagicAST ([2faf982](https://github.com/chaoticgoodcomputing/flowthru/commit/2faf98264d2dca31e48db7a45c4dda0ac248f920))
* resolve issues with NX command. ([3f98a9e](https://github.com/chaoticgoodcomputing/flowthru/commit/3f98a9ead90d8fc89e5c5eff20128146cc4f957a))
* rollback umap opts ([6f5e329](https://github.com/chaoticgoodcomputing/flowthru/commit/6f5e32965f1aa47df71ed5b57182cffa688b4522))
* separate reviews preprocessing to separate node, strengthen null value check with PDV ([2976e6e](https://github.com/chaoticgoodcomputing/flowthru/commit/2976e6e11201a941d9be156138d28becb24af06e))


### Documentation

* add dotnext ([e20c9f9](https://github.com/chaoticgoodcomputing/flowthru/commit/e20c9f91f1d24bf342527d69dfc688d69818d660))
* doc comments on pure spaceflights ([9fcfb5c](https://github.com/chaoticgoodcomputing/flowthru/commit/9fcfb5c44b1b5b20075f61f5aa0ad0fc8eb4ed83))
* minor atlas doc changes ([b56039e](https://github.com/chaoticgoodcomputing/flowthru/commit/b56039ee7b9128bf12661406995256bc2ff1b893))
* test suite docs ([4ae8eca](https://github.com/chaoticgoodcomputing/flowthru/commit/4ae8ecaef65f6e600c0829e84a3b384b9ac3a3b8))
* tutorial improvements ([3488267](https://github.com/chaoticgoodcomputing/flowthru/commit/3488267c20e750c428442fa6d7c22a64ea1675c7))
* update flowthru docs ([fbe08f5](https://github.com/chaoticgoodcomputing/flowthru/commit/fbe08f5b9196aca0e0dbcbaad9fa05f02c184a92))
* update readme ([929cc64](https://github.com/chaoticgoodcomputing/flowthru/commit/929cc6413ab4b4db0aea5f1283a120b66d860845))
* xdocs cleanup ([5ad7d2e](https://github.com/chaoticgoodcomputing/flowthru/commit/5ad7d2ef778ae6d4458df88e23bc23e303c8a4c8))
* xdocs cython ([bc58f7a](https://github.com/chaoticgoodcomputing/flowthru/commit/bc58f7ae50db6c0570c64920f3c5de3a4495a193))

## [0.1.0] - 2025-12-25

### Added

- Initial changelog start
- NuGet publish
