using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Gql;
using Flowthru.Extensions.GQL.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.Gql;
using StrawberryShake;

namespace Flowthru.Extensions.GQL.Tests.Laws;

/// <summary>
/// A stand-in GraphQL endpoint for the laws: it answers with the users it
/// holds, or with null data when it holds none (the missing source).
/// </summary>
internal sealed class UserEndpoint
{
  private TestUser[]? _users;

  public UserEndpoint(params TestUser[]? users) => _users = users;

  public static TestUser[] Users { get; } =
    [new() { Id = 1, Name = "Alice" }, new() { Id = 2, Name = "Bob" }];

  public Task<IOperationResult<TestPagedResult>> Page(CancellationToken _) =>
    Task.FromResult<IOperationResult<TestPagedResult>>(
      _users is null
        ? StubOperationResult<TestPagedResult>.EmptyData()
        : StubOperationResult<TestPagedResult>.Success(new TestPagedResult { Nodes = _users })
    );

  public Task<IOperationResult<TestSingleResult>> Single(CancellationToken _) =>
    Task.FromResult<IOperationResult<TestSingleResult>>(
      _users is not [var user, ..]
        ? StubOperationResult<TestSingleResult>.EmptyData()
        : StubOperationResult<TestSingleResult>.Success(new TestSingleResult { User = user })
    );

  public Task<IOperationResult> Mutate(TestUser user, CancellationToken _)
  {
    _users = [user];
    return Task.FromResult<IOperationResult>(StubOperationResult<TestSingleResult>.Success(new()));
  }
}

internal sealed class TestUserComparer : IEqualityComparer<TestUser>
{
  public static TestUserComparer Instance { get; } = new();

  public bool Equals(TestUser? x, TestUser? y) => x?.Id == y?.Id && x?.Name == y?.Name;

  public int GetHashCode(TestUser obj) => HashCode.Combine(obj.Id, obj.Name);
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against
/// <see cref="GqlEnumerableStorageAdapter{TResult, T}"/> (read-only). A query
/// that answers with null data is the missing source.
/// </summary>
[LawsSubject(typeof(GqlEnumerableStorageAdapter<,>))]
[TestFixture]
public class GqlEnumerableStorageAdapterLaws : IStorageAdapterLaws<IEnumerable<TestUser>>
{
  internal static IStorageAdapter<IEnumerable<TestUser>> Over(UserEndpoint endpoint) =>
    new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      "users",
      endpoint.Page,
      r => r.Nodes
    );

  protected override IStorageAdapter<IEnumerable<TestUser>> CreateWellFormed() =>
    Over(new UserEndpoint(UserEndpoint.Users));

  protected override IStorageAdapter<IEnumerable<TestUser>> CreateMissingSource() =>
    Over(new UserEndpoint(null));

  protected override ValidationErrorType MissingSourceErrorType => ValidationErrorType.EmptyDataset;

  protected override IEnumerable<TestUser> SampleData => UserEndpoint.Users;
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against
/// <see cref="GqlSingleStorageAdapter{TResult, T}"/> with a mutation, so it
/// round-trips through the endpoint. A query that answers with null data is
/// the missing source.
/// </summary>
[LawsSubject(typeof(GqlSingleStorageAdapter<,>))]
[TestFixture]
public class GqlSingleStorageAdapterLaws : IStorageAdapterLaws<TestUser>
{
  private static IStorageAdapter<TestUser> Over(UserEndpoint endpoint) =>
    new GqlSingleStorageAdapter<TestSingleResult, TestUser>(
      "user",
      endpoint.Single,
      r => r.User!,
      endpoint.Mutate
    );

  protected override IStorageAdapter<TestUser> CreateWellFormed() =>
    Over(new UserEndpoint(UserEndpoint.Users));

  protected override IStorageAdapter<TestUser> CreateMissingSource() =>
    Over(new UserEndpoint(null));

  protected override ValidationErrorType MissingSourceErrorType => ValidationErrorType.EmptyDataset;

  protected override TestUser SampleData { get; } = new() { Id = 7, Name = "Grace" };

  protected override IEqualityComparer<TestUser>? Comparer => TestUserComparer.Instance;
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against
/// <see cref="GqlQueryStorageAdapter{TResult, T}"/> (read-only). A query that
/// answers with null data is the missing source.
/// </summary>
[LawsSubject(typeof(GqlQueryStorageAdapter<,>))]
[TestFixture]
public class GqlQueryStorageAdapterLaws : IStorageAdapterLaws<GqlQuery<TestPagedResult, TestUser>>
{
  private static IStorageAdapter<GqlQuery<TestPagedResult, TestUser>> Over(UserEndpoint endpoint) =>
    new GqlQueryStorageAdapter<TestPagedResult, TestUser>(
      new GqlQuery<TestPagedResult, TestUser>(
        "users",
        endpoint.Page,
        r => r.Nodes,
        allowEmptyData: false
      )
    );

  protected override IStorageAdapter<GqlQuery<TestPagedResult, TestUser>> CreateWellFormed() =>
    Over(new UserEndpoint(UserEndpoint.Users));

  protected override IStorageAdapter<GqlQuery<TestPagedResult, TestUser>> CreateMissingSource() =>
    Over(new UserEndpoint(null));

  protected override GqlQuery<TestPagedResult, TestUser> SampleData =>
    new("users", new UserEndpoint(UserEndpoint.Users).Page, r => r.Nodes, allowEmptyData: false);
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against the filtered
/// <see cref="GqlQueryStorageAdapter{TFilter, TResult, T}"/> (read-only). A
/// query that answers with null data is the missing source.
/// </summary>
[LawsSubject(typeof(GqlQueryStorageAdapter<,,>))]
[TestFixture]
public class GqlFilteredQueryStorageAdapterLaws
  : IStorageAdapterLaws<GqlQuery<TestFilter, TestPagedResult, TestUser>>
{
  private static GqlQuery<TestFilter, TestPagedResult, TestUser> Query(UserEndpoint endpoint) =>
    new("users", (_, ct) => endpoint.Page(ct), r => r.Nodes, allowEmptyData: false);

  protected override IStorageAdapter<
    GqlQuery<TestFilter, TestPagedResult, TestUser>
  > CreateWellFormed() =>
    new GqlQueryStorageAdapter<TestFilter, TestPagedResult, TestUser>(
      Query(new UserEndpoint(UserEndpoint.Users))
    );

  protected override IStorageAdapter<
    GqlQuery<TestFilter, TestPagedResult, TestUser>
  > CreateMissingSource() =>
    new GqlQueryStorageAdapter<TestFilter, TestPagedResult, TestUser>(
      Query(new UserEndpoint(null))
    );

  protected override GqlQuery<TestFilter, TestPagedResult, TestUser> SampleData =>
    Query(new UserEndpoint(UserEndpoint.Users));
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against the throttling wrapper a
/// GQL binding with an endpoint dependency builds, over the collection
/// adapter.
/// </summary>
[LawsSubject(typeof(ThrottledGqlAdapter<>))]
[TestFixture]
public class ThrottledGqlAdapterLaws : IStorageAdapterLaws<IEnumerable<TestUser>>
{
  private static IStorageAdapter<IEnumerable<TestUser>> Over(UserEndpoint endpoint) =>
    new ThrottledGqlAdapter<IEnumerable<TestUser>>(
      GqlEnumerableStorageAdapterLaws.Over(endpoint),
      new ServiceDependency.External(new GqlEndpointDependency("https://laws.example/graphql", 2))
    );

  protected override IStorageAdapter<IEnumerable<TestUser>> CreateWellFormed() =>
    Over(new UserEndpoint(UserEndpoint.Users));

  protected override IStorageAdapter<IEnumerable<TestUser>> CreateMissingSource() =>
    Over(new UserEndpoint(null));

  protected override ValidationErrorType MissingSourceErrorType => ValidationErrorType.EmptyDataset;

  protected override IEnumerable<TestUser> SampleData => UserEndpoint.Users;
}
