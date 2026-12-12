using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Gql;
using Flowthru.Extensions.GQL.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.Gql;
using StrawberryShake;

namespace Flowthru.Extensions.GQL.Tests.Laws;

/// <summary>Query stand-ins for the GraphQL adapters' facet laws; none is called.</summary>
internal static class GqlLawQueries
{
  public static Task<IOperationResult<TestPagedResult>> Users(CancellationToken ct) =>
    Task.FromResult<IOperationResult<TestPagedResult>>(
      StubOperationResult<TestPagedResult>.Success(new TestPagedResult { Nodes = [] })
    );

  public static Task<IOperationResult<TestSingleResult>> User(CancellationToken ct) =>
    Task.FromResult<IOperationResult<TestSingleResult>>(
      StubOperationResult<TestSingleResult>.Success(new TestSingleResult())
    );

  public static GqlEnumerableStorageAdapter<TestPagedResult, TestUser> Enumerable() =>
    new("Users", Users, r => r.Nodes);

  public static ServiceDependency Endpoint() =>
    new ServiceDependency.External(new GqlEndpointDependency("https://gql.invalid", 2));
}

/// <summary>Runs <see cref="IHasStorageKindLaws{T}"/> against <see cref="GqlEnumerableStorageAdapter{TResult, T}"/>.</summary>
[LawsSubject(typeof(GqlEnumerableStorageAdapter<,>))]
[TestFixture]
public class GqlEnumerableStorageAdapterStorageKindLaws : IHasStorageKindLaws<IEnumerable<TestUser>>
{
  protected override IStorageAdapter<IEnumerable<TestUser>> CreateAdapter() =>
    GqlLawQueries.Enumerable();
}

/// <summary>Runs <see cref="IHasStorageKindLaws{T}"/> against <see cref="GqlSingleStorageAdapter{TResult, T}"/>.</summary>
[LawsSubject(typeof(GqlSingleStorageAdapter<,>))]
[TestFixture]
public class GqlSingleStorageAdapterStorageKindLaws : IHasStorageKindLaws<TestUser>
{
  protected override IStorageAdapter<TestUser> CreateAdapter() =>
    new GqlSingleStorageAdapter<TestSingleResult, TestUser>(
      "User",
      GqlLawQueries.User,
      r => r.User!
    );
}

/// <summary>Runs <see cref="IHasStorageKindLaws{T}"/> against <see cref="GqlQueryStorageAdapter{TResult, T}"/>.</summary>
[LawsSubject(typeof(GqlQueryStorageAdapter<,>))]
[TestFixture]
public class GqlQueryStorageAdapterStorageKindLaws
  : IHasStorageKindLaws<GqlQuery<TestPagedResult, TestUser>>
{
  protected override IStorageAdapter<GqlQuery<TestPagedResult, TestUser>> CreateAdapter() =>
    new GqlQueryStorageAdapter<TestPagedResult, TestUser>(
      new GqlQuery<TestPagedResult, TestUser>(
        label: "Users",
        queryFunc: GqlLawQueries.Users,
        selectData: r => r.Nodes,
        allowEmptyData: false
      )
    );
}

/// <summary>
/// Runs <see cref="IHasStorageKindLaws{T}"/> against
/// <see cref="GqlQueryStorageAdapter{TFilter, TResult, T}"/>.
/// </summary>
[LawsSubject(typeof(GqlQueryStorageAdapter<,,>))]
[TestFixture]
public class GqlFilteredQueryStorageAdapterStorageKindLaws
  : IHasStorageKindLaws<GqlQuery<TestFilter, TestPagedResult, TestUser>>
{
  protected override IStorageAdapter<
    GqlQuery<TestFilter, TestPagedResult, TestUser>
  > CreateAdapter() =>
    new GqlQueryStorageAdapter<TestFilter, TestPagedResult, TestUser>(
      new GqlQuery<TestFilter, TestPagedResult, TestUser>(
        label: "Users",
        queryFunc: (_, ct) => GqlLawQueries.Users(ct),
        selectData: r => r.Nodes,
        allowEmptyData: false
      )
    );
}

/// <summary>
/// Runs <see cref="IHasStorageKindLaws{T}"/> against the adapter a throttled
/// GraphQL binding wraps around its query.
/// </summary>
[LawsSubject(typeof(ThrottledGqlAdapter<>))]
[TestFixture]
public class ThrottledGqlAdapterStorageKindLaws : IHasStorageKindLaws<IEnumerable<TestUser>>
{
  protected override IStorageAdapter<IEnumerable<TestUser>> CreateAdapter() =>
    new ThrottledGqlAdapter<IEnumerable<TestUser>>(
      GqlLawQueries.Enumerable(),
      GqlLawQueries.Endpoint()
    );
}

/// <summary>
/// Runs <see cref="IHasServiceDependenciesLaws{T}"/> against the adapter a
/// throttled GraphQL binding wraps around its query.
/// </summary>
[LawsSubject(typeof(ThrottledGqlAdapter<>))]
[TestFixture]
public class ThrottledGqlAdapterServiceDependencyLaws
  : IHasServiceDependenciesLaws<IEnumerable<TestUser>>
{
  protected override IStorageAdapter<IEnumerable<TestUser>> CreateAdapter() =>
    new ThrottledGqlAdapter<IEnumerable<TestUser>>(
      GqlLawQueries.Enumerable(),
      GqlLawQueries.Endpoint()
    );
}
