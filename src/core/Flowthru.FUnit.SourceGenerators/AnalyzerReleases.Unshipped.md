; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

| Rule ID | Category       | Severity | Notes                                                               |
| ------- | -------------- | -------- | ------------------------------------------------------------------- |
| FU001   | Flowthru.FUnit | Warning  | [FlowthruStep] class has no [FUnitStepTest] coverage                |
| FU002   | Flowthru.FUnit | Warning  | FUnitContext subclass not guarded by #if FUNIT_ENABLED              |
| FU100   | Flowthru.FUnit | Warning  | [FUnitStepTest] step has unregistered service dependency            |
| FU200   | Flowthru.FUnit | Error    | Item test names a check label the item doesn't have                 |
| FU201   | Flowthru.FUnit | Warning  | Item has tests, but none fails one of its checks                    |
| FU202   | Flowthru.FUnit | Error    | Fixture format can't hold the item under test                       |
| FU203   | Flowthru.FUnit | Warning  | Item-test method has neither a fixture nor [FUnitItemTest]          |
| FU204   | Flowthru.FUnit | Warning  | [FUnitItemTest] method's fixture attributes are ignored             |
| FU205   | Flowthru.FUnit | Warning  | [FUnitItemTest] method's outcome attributes are ignored             |
| FU206   | Flowthru.FUnit | Error    | Fixture test signature FUnit can't call                             |
| FU207   | Flowthru.FUnit | Error    | [FailsToLoad] test expects a declared check to fail or pass         |
