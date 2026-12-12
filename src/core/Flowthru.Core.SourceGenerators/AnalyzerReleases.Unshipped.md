; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

| Rule ID | Category            | Severity | Notes                                                                             |
| ------- | ------------------- | -------- | --------------------------------------------------------------------------------- |
| FT0001  | Flowthru.Algebra    | Error    | Switch over closed sum is missing case                                            |
| FT1001  | Flowthru.Schema     | Error    | FlowthruSchema type must be partial                                               |
| FT1002  | Flowthru.Schema     | Warning  | Conflicting manual schema interface                                               |
| FT1003  | Flowthru.Schema     | Error    | FlowthruColumn backing type must be a recognized scalar                           |
| FT1004  | Flowthru.Schema     | Error    | FlowthruColumn declarations disagree on backing type                              |
| FT1005  | Flowthru.Schema     | Error    | Item schema property is mutable                                                   |
| FT1006  | Flowthru.Schema     | Error    | FlowthruColumn declarations give a NewType conflicting Definitions                |
| FT1101  | Flowthru.Step       | Error    | Step factory class missing [FlowthruStep] attribute                               |
| FT1102  | Flowthru.Step       | Error    | Read-only catalog item used as step output                                        |
| FT1201  | Flowthru.Storage    | Error    | Format claims to stream but materialises its input                                |
| FT1301  | Flowthru.Step       | Error    | Step extension misses minimum container support                                   |
| FT1303  | Flowthru.Step       | Error    | Step extension capability/marshaller mismatch                                     |
| FT1401  | Flowthru.Catalog    | Error    | Single-value Check on a row item                                                  |
| FT1402  | Flowthru.Catalog    | Error    | Dataset check on a pre-flight sample                                              |
| FT1403  | Flowthru.Catalog    | Error    | BeforeWrite/AfterWrite check on an item declared .ReadOnly()                      |
| FT1404  | Flowthru.Catalog    | Error    | Resource check at a timing other than pre-flight or on-demand                     |
| FT1405  | Flowthru.Catalog    | Error    | Check or observation label passed positionally instead of as label:               |
| FT1406  | Flowthru.Catalog    | Error    | Item label is not a valid configuration key                                       |
| FT1407  | Flowthru.Catalog    | Error    | Built-in check at a timing it can't run at, or a write target on a read-only item |
| FT1408  | Flowthru.Catalog    | Error    | Observation at a timing it can't run at (sample, or write on a read-only item)    |
| FT1409  | Flowthru.Catalog    | Error    | Grouped check whose at: can't be narrowed by its group's                          |
| FT1410  | Flowthru.Catalog    | Error    | Item declared without .Bind in a strict catalog                                   |
| FT1411  | Flowthru.Catalog    | Warning  | Catalog item doc comment is not well-formed XML                                   |
| FT1412  | Flowthru.Catalog    | Error    | Environment case has no public parameterless constructor                          |
| FT1413  | Flowthru.Catalog    | Warning  | Environment case is not sealed                                                    |
| FT1414  | Flowthru.Catalog    | Error    | Capability view on an item whose declaration doesn't opt in                       |
| FT1415  | Flowthru.Catalog    | Error    | Write-only catalog item used as step input                                        |
| FT1416  | Flowthru.Catalog    | Error    | .Constrain(…) is replaced by constraints and opt-ins                              |
| FT1417  | Flowthru.Catalog    | Error    | Capability opt-in declared after .Bind(…)                                         |
| FT1418  | Flowthru.Storage    | Error    | Removed StorageTraits member                                                      |
| FT1419  | Flowthru.Catalog    | Error    | Recorded metadata item isn't declared .Persistent()                               |
| FT1420  | Flowthru.Catalog    | Error    | BindRecordedMetadata override returns an untyped binding                          |
| FT1421  | Flowthru.Catalog    | Error    | AtPath given a relative path                                                      |
| FT1422  | Flowthru.Catalog    | Error    | The data root is replaced by named roots                                          |
| FT1425  | Flowthru.Catalog    | Error    | Step output whose binding can only be read                                        |
| FT1426  | Flowthru.Catalog    | Error    | Item declaration binds twice                                                      |
| FT1427  | Flowthru.Catalog    | Warning  | .CheckExists() is on by default                                                   |
| FT1428  | Flowthru.Catalog    | Info     | Explicit at: restates the Auto timings                                            |
| FT2001  | Flowthru.Validation | Error    | Single-producer invariant violated                                                |
| FT2002  | Flowthru.Validation | Error    | Step type alignment violated                                                      |
| FT2010  | Flowthru.Validation | Warning  | Schema property uses a set type that may not round-trip correctly                 |
| FT3001  | Flowthru.Validation | Error    | Pre-flight: duplicate producer                                                    |
| FT3002  | Flowthru.Validation | Error    | Pre-flight: circular dependency                                                   |
| FT3003  | Flowthru.Validation | Error    | Pre-flight: missing input                                                         |
| FT3004  | Flowthru.Validation | Error    | Pre-flight: schema drift                                                          |
| FT3005  | Flowthru.Validation | Error    | Pre-flight: inspection failed                                                     |
| FT3006  | Flowthru.Validation | Error    | Pre-flight: registration check failed                                             |
| FT3007  | Flowthru.Validation | Error    | Pre-flight: duplicate label                                                       |
| FT3008  | Flowthru.Validation | Error    | Pre-flight: bulk transfer rung unavailable                                        |
| FT3009  | Flowthru.Validation | Error    | Pre-flight: item check failed                                                     |
| FT3010  | Flowthru.Validation | Error    | Pre-flight: item constraint unsatisfied                                           |
| FT3011  | Flowthru.Validation | Error    | Pre-flight: item binding failed (missing service, malformed override)             |
| FT3012  | Flowthru.Validation | Error    | Pre-flight: selected environment matches no case                                  |
| FT3013  | Flowthru.Validation | Error    | Pre-flight: a step writes an item its Catalog Developer bound read-only           |
| FT3014  | Flowthru.Validation | Error    | Pre-flight: the cache manifest is newer or unreadable and was not overwritten     |
| FT3015  | Flowthru.Validation | Error    | Pre-flight: a check asks for a timing a step's use of its item can't honor        |
| FT3016  | Flowthru.Validation | Error    | Pre-flight: a slice pattern or flow label matches nothing                         |
| FT3017  | Flowthru.Validation | Error    | Pre-flight: a configuration override reaches no item or no key its binding reads  |
| FT3018  | Flowthru.Validation | Error    | Pre-flight: a Flowthru:Roots override names no root an item or the host uses      |
| FT3019  | Flowthru.Validation | Error    | Pre-flight: local bindings name a root nothing binds                              |
| FT3020  | Flowthru.Validation | Error    | Pre-flight: recorded state is at an older version and needs flowthru migrate      |
| FT3021  | Flowthru.Validation | Error    | Pre-flight: recorded metadata is newer or unreadable and was not overwritten      |
| FT3022  | Flowthru.Validation | Error    | Pre-flight: a staging item has no rung to publish it to its item                  |
| FT3023  | Flowthru.Validation | Error    | Pre-flight: a transient item's store can't delete what it stores                  |
| FT3024  | Flowthru.Validation | Error    | Pre-flight: provisioning an item's namespace or table failed                      |
| FT3025  | Flowthru.Validation | Error    | Pre-flight: a step mixes staged and direct writes on a single-writer store       |
| FT3030  | Flowthru.Validation | Error    | Pre-flight: the state lock is held by another operation                           |
| FT3031  | Flowthru.Validation | Error    | Pre-flight: recorded metadata is bound to a store that can't hold a state lock    |
| FT3032  | Flowthru.Validation | Error    | Pre-flight: the state lock record couldn't be read, written or understood         |
| FT3033  | Flowthru.Validation | Error    | Pre-flight: recorded metadata is a catalog item not declared .Persistent()        |
| FT3034  | Flowthru.Validation | Error    | Pre-flight: the state store says it can't keep Flowthru's state in this host       |
| FT3040  | Flowthru.Validation | Error    | Pre-flight: the state store ignores conditional writes, so its lock can't exclude    |
| FT4001  | Flowthru.Runtime    | Error    | Runtime: external failure                                                         |
| FT4002  | Flowthru.Runtime    | Error    | Runtime: step failed                                                              |
| FT4003  | Flowthru.Runtime    | Error    | Runtime: cancelled                                                                |
| FT4004  | Flowthru.Runtime    | Error    | Runtime: invariant violated                                                       |
| FT4005  | Flowthru.Runtime    | Error    | Runtime: schema mismatch                                                          |
| FT4006  | Flowthru.Runtime    | Error    | Runtime: constraint violated                                                      |
| FT4007  | Flowthru.Runtime    | Error    | Runtime: item check failed before write                                           |
| FT4008  | Flowthru.Runtime    | Error    | Runtime: a step it depends on failed, so it did not run                           |
| FT4011  | Flowthru.Runtime    | Error    | Runtime: the state lock was lost while the operation ran                          |
| FT5001  | Flowthru.FUnit      | Warning  | FUnit context registered no fixtures                                              |
| FT5002  | Flowthru.FUnit      | Warning  | Core code attempts throw inside of method with IO/Eff return value                |
| FT5003  | Flowthru.Security   | Warning  | SecretText.Reveal() used in a log / interpolation / format position               |

### New Suppressors

| Suppression ID | Suppresses | Notes                                                                         |
| -------------- | ---------- | ----------------------------------------------------------------------------- |
| FTS0001        | CS8509     | Switch over a closed sum (private constructor) handles every case; see FT0001 |
