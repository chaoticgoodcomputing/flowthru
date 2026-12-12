namespace Flowthru.Diagnostics;

/// <summary>
/// Pattern-matches a <see cref="PreFlightError"/> closed sum to its
/// FT diagnostic code and human-readable category. Mirrors
/// <see cref="RuntimeErrorClassifier"/> for the pre-flight phase.
/// </summary>
public sealed record PreFlightErrorReport(
  string DiagnosticCode,
  string Category,
  string Message,
  PreFlightError Error
);

/// <summary>
/// Static classifier that turns a <see cref="PreFlightError"/> into a
/// <see cref="PreFlightErrorReport"/> with FT3xxx-range diagnostic
/// codes.
/// </summary>
public static class PreFlightErrorClassifier
{
  /// <summary>
  /// Classify <paramref name="error"/> into a
  /// <see cref="PreFlightErrorReport"/>.
  /// </summary>
  public static PreFlightErrorReport Classify(PreFlightError error)
  {
    if (error is null)
      throw new ArgumentNullException(nameof(error));
    return error switch
    {
      PreFlightError.DuplicateProducer d => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightDuplicateProducer,
        "DuplicateProducer",
        d.Message,
        d
      ),
      PreFlightError.CircularDependency c => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightCircularDependency,
        "CircularDependency",
        c.Message,
        c
      ),
      PreFlightError.DuplicateLabel l => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightDuplicateLabel,
        "DuplicateLabel",
        l.Message,
        l
      ),
      PreFlightError.MissingInput m => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightMissingInput,
        "MissingInput",
        m.Message,
        m
      ),
      PreFlightError.SchemaDrift s => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightSchemaDrift,
        "SchemaDrift",
        s.Message,
        s
      ),
      PreFlightError.InspectionFailed i => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightInspectionFailed,
        "InspectionFailed",
        i.Message,
        i
      ),
      PreFlightError.RegistrationCheckFailed r => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightRegistrationCheckFailed,
        "RegistrationCheckFailed",
        r.Message,
        r
      ),
      PreFlightError.BulkTransferRungUnavailable b => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightBulkTransferRungUnavailable,
        "BulkTransferRungUnavailable",
        b.Message,
        b
      ),
      PreFlightError.PublishRungUnavailable pr => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightPublishRungUnavailable,
        "PublishRungUnavailable",
        pr.Message,
        pr
      ),
      PreFlightError.TransientItemUndeletable tu => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightTransientItemUndeletable,
        "TransientItemUndeletable",
        tu.Message,
        tu
      ),
      PreFlightError.StagedWriteMix sm => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightStagedWriteMix,
        "StagedWriteMix",
        sm.Message,
        sm
      ),
      PreFlightError.ProvisioningFailed pf => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightProvisioningFailed,
        "ProvisioningFailed",
        pf.Message,
        pf
      ),
      PreFlightError.CheckFailed cf => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightCheckFailed,
        "CheckFailed",
        cf.Message,
        cf
      ),
      PreFlightError.ConstraintUnsatisfied cu => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightConstraintUnsatisfied,
        "ConstraintUnsatisfied",
        cu.Message,
        cu
      ),
      PreFlightError.BindingFailed bf => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightBindingFailed,
        "BindingFailed",
        bf.Message,
        bf
      ),
      PreFlightError.RootUnbound ru => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightRootUnbound,
        "RootUnbound",
        ru.Message,
        ru
      ),
      PreFlightError.RootOverrideReachesNothing ro => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightRootOverrideReachesNothing,
        "RootOverrideReachesNothing",
        ro.Message,
        ro
      ),
      PreFlightError.SliceMatchesNothing sm => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightSliceMatchesNothing,
        "SliceMatchesNothing",
        sm.Message,
        sm
      ),
      PreFlightError.OverrideReachesNothing on => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightOverrideReachesNothing,
        "OverrideReachesNothing",
        on.Message,
        on
      ),
      PreFlightError.UnknownEnvironment ue => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightUnknownEnvironment,
        "UnknownEnvironment",
        ue.Message,
        ue
      ),
      PreFlightError.ReadOnlyItemWritten ro => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightReadOnlyItemWritten,
        "ReadOnlyItemWritten",
        ro.Message,
        ro
      ),
      PreFlightError.CheckUnhonorable cu => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightCheckUnhonorable,
        "CheckUnhonorable",
        cu.Message,
        cu
      ),
      PreFlightError.CacheManifestRefused cm => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightCacheManifestRefused,
        "CacheManifestRefused",
        cm.Message,
        cm
      ),
      PreFlightError.StateNeedsMigration sm => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightStateNeedsMigration,
        "StateNeedsMigration",
        sm.Message,
        sm
      ),
      PreFlightError.RecordedMetadataRefused rm => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightRecordedMetadataRefused,
        "RecordedMetadataRefused",
        rm.Message,
        rm
      ),
      PreFlightError.StateLocked sl => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightStateLocked,
        "StateLocked",
        sl.Message,
        sl
      ),
      PreFlightError.StateStoreCannotLock sc => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightStateStoreCannotLock,
        "StateStoreCannotLock",
        sc.Message,
        sc
      ),
      PreFlightError.StateLockFailed sf => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightStateLockFailed,
        "StateLockFailed",
        sf.Message,
        sf
      ),
      PreFlightError.StateLockUnsafe su => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightStateLockUnsafe,
        "StateLockUnsafe",
        su.Message,
        su
      ),
      PreFlightError.RecordedMetadataNotPersistent np => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightRecordedMetadataNotPersistent,
        "RecordedMetadataNotPersistent",
        np.Message,
        np
      ),
      PreFlightError.StateStoreUnusable su => new PreFlightErrorReport(
        FlowthruDiagnosticCodes.PreFlightStateStoreUnusable,
        "StateStoreUnusable",
        su.Message,
        su
      ),
      PreFlightError.External e => new PreFlightErrorReport(
        e.Cause.DiagnosticCode,
        e.Cause.Category,
        e.Message,
        e
      ),
      _ => throw new InvalidOperationException("Unreachable: PreFlightError is a closed sum"),
    };
  }
}
