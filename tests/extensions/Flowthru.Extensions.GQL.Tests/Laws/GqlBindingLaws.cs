using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Gql;
using Flowthru.Extensions.GQL.Tests.Fixtures;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.GQL.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="GqlCollectionBinding{TResult, TRow, TClient}"/>,
/// including the throttling options every GraphQL binding shares.
/// </summary>
[TestFixture]
public class GqlCollectionBindingLaws : IBindingLaws<IEnumerable<TestUser>>
{
  protected override IBinding<IEnumerable<TestUser>> CreateBinding() =>
    Item.Of<IEnumerable<TestUser>>("Users")
      .Bind(b => b.Using<UsersClient>().Gql((c, ct) => c.GetUsers(ct), r => r.Nodes))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      ["AllowEmpty"] = "true",
      ["Endpoint"] = "https://example.com/graphql",
      ["MaxConcurrency"] = "4",
    };
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="GqlRelayBinding{TResult, TRow, TClient}"/>,
/// a paged binding with a <c>PageSize</c> option.
/// </summary>
[TestFixture]
public class GqlRelayBindingLaws : IBindingLaws<IEnumerable<TestUser>>
{
  private static readonly RelayPaginationStrategy<TestPagedResult, TestUser> Relay =
    Pagination.Relay<TestPagedResult, TestUser>(
      r => r.Nodes,
      r => r.PageInfo is { } p ? new PageInfo(p.HasNextPage, p.EndCursor) : null
    );

  protected override IBinding<IEnumerable<TestUser>> CreateBinding() =>
    Item.Of<IEnumerable<TestUser>>("Users")
      .Bind(b => b.Using<UsersClient>().Gql((c, after, n, ct) => c.GetPage(after, n, ct), Relay))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["AllowEmpty"] = "true", ["PageSize"] = "25" };
}
