using Flowthru.Caching;
using Flowthru.Data.Quality;

namespace Flowthru.Core.Tests.Caching;

/// <summary>Invalid marks with one failed check, for tests that only need some mark.</summary>
internal static class TestMarks
{
  /// <summary>One failed <c>AfterWrite</c> check, keyed by <paramref name="checkId"/>.</summary>
  public static IReadOnlyDictionary<string, MarkedFailure> Failed(
    string checkId,
    string checkLabel,
    string detail,
    DateTimeOffset? at = null
  ) =>
    new Dictionary<string, MarkedFailure>
    {
      [checkId] = new(
        checkLabel,
        DefinitionHash: $"hash-{checkId}",
        ItemFingerprint: "fp",
        CheckAt.AfterWrite,
        detail,
        at ?? DateTimeOffset.UnixEpoch
      ),
    };

  /// <summary>A mark whose one failed check is <paramref name="checkId"/>.</summary>
  public static InvalidItemMark Mark(
    string checkId,
    string checkLabel,
    string detail,
    DateTimeOffset at
  ) => new(Failed(checkId, checkLabel, detail, at), at);
}
