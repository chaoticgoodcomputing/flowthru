using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Gql;
using Flowthru.Extensions.GQL.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.GQL.Tests.Laws;

/// <summary>The context a GraphQL binding builds its adapter in: a host holding the client.</summary>
internal static class GqlLawContext
{
  public static BindingContext With(UsersClient client) =>
    new BindingContext(
      services: new ServiceCollection().AddSingleton(client).BuildServiceProvider()
    ).ForItem("Users");
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="GqlCollectionBinding{TResult, TRow, TClient}"/>,
/// including the throttling options every GraphQL binding shares.
/// </summary>
[LawsSubject(typeof(GqlCollectionBinding<,,>))]
[TestFixture]
public class GqlCollectionBindingLaws : IBindingLaws<IEnumerable<TestUser>>
{
  protected override IBinding<IEnumerable<TestUser>> CreateBinding() =>
    Item.Of<IEnumerable<TestUser>>("Users")
      .Bind(b => b.Using<UsersClient>().Gql((c, ct) => c.GetUsers(ct), r => r.Nodes))
      .Binding!;

  protected override BindingContext Context => GqlLawContext.With(new UsersClient());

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
[LawsSubject(typeof(GqlRelayBinding<,,>))]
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

  protected override BindingContext Context => GqlLawContext.With(new UsersClient());

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["AllowEmpty"] = "true", ["PageSize"] = "25" };
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="GqlOffsetBinding{TResult, TRow, TClient}"/>,
/// a paged binding with a <c>PageSize</c> option.
/// </summary>
[LawsSubject(typeof(GqlOffsetBinding<,,>))]
[TestFixture]
public class GqlOffsetBindingLaws : IBindingLaws<IEnumerable<TestUser>>
{
  private static readonly OffsetPaginationStrategy<TestPagedResult, TestUser> Offset =
    Pagination.Offset<TestPagedResult, TestUser>(r => r.Nodes, r => r.Total);

  protected override IBinding<IEnumerable<TestUser>> CreateBinding() =>
    Item.Of<IEnumerable<TestUser>>("Users")
      .Bind(b =>
        b.Using<UsersClient>().Gql((c, skip, take, ct) => c.GetOffset(skip, take, ct), Offset)
      )
      .Binding!;

  protected override BindingContext Context => GqlLawContext.With(new UsersClient());

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["AllowEmpty"] = "true", ["PageSize"] = "25" };
}

/// <summary>Runs <see cref="IBindingLaws{T}"/> against <see cref="GqlSingleBinding{TResult, T, TClient}"/>.</summary>
[LawsSubject(typeof(GqlSingleBinding<,,>))]
[TestFixture]
public class GqlSingleBindingLaws : IBindingLaws<TestUser>
{
  protected override IBinding<TestUser> CreateBinding() =>
    Item.Of<TestUser>("First")
      .Bind(b => b.Using<UsersClient>().GqlSingle((c, ct) => c.GetFirst(ct), r => r.User!))
      .Binding!;

  protected override BindingContext Context => GqlLawContext.With(new UsersClient());

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["Endpoint"] = "https://example.com/graphql" };
}

/// <summary>Runs <see cref="IBindingLaws{T}"/> against <see cref="GqlDeferredBinding{TResult, TRow, TClient}"/>.</summary>
[LawsSubject(typeof(GqlDeferredBinding<,,>))]
[TestFixture]
public class GqlDeferredBindingLaws : IBindingLaws<GqlQuery<TestPagedResult, TestUser>>
{
  protected override IBinding<GqlQuery<TestPagedResult, TestUser>> CreateBinding() =>
    Item.Of<GqlQuery<TestPagedResult, TestUser>>("DeferredUsers")
      .Bind(b => b.Using<UsersClient>().GqlDeferred((c, ct) => c.GetUsers(ct), r => r.Nodes))
      .Binding!;

  protected override BindingContext Context => GqlLawContext.With(new UsersClient());

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["Endpoint"] = "https://example.com/graphql" };
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against
/// <see cref="GqlFilteredDeferredBinding{TFilter, TResult, TRow, TClient}"/>.
/// </summary>
[LawsSubject(typeof(GqlFilteredDeferredBinding<,,,>))]
[TestFixture]
public class GqlFilteredDeferredBindingLaws
  : IBindingLaws<GqlQuery<NameFilter, TestPagedResult, TestUser>>
{
  protected override IBinding<GqlQuery<NameFilter, TestPagedResult, TestUser>> CreateBinding() =>
    Item.Of<GqlQuery<NameFilter, TestPagedResult, TestUser>>("FilteredUsers")
      .Bind(b =>
        b.Using<UsersClient>()
          .GqlDeferred((c, filter, ct) => c.GetUsersNamed(filter, ct), r => r.Nodes)
      )
      .Binding!;

  protected override BindingContext Context => GqlLawContext.With(new UsersClient());

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["Endpoint"] = "https://example.com/graphql" };
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against
/// <see cref="GqlWritableSingleBinding{TResult, T, TClient}"/>: a single query
/// with a mutation, so it can be written. The mutation renames the user the
/// query reads, so a save reads back.
/// </summary>
[LawsSubject(typeof(GqlWritableSingleBinding<,,>))]
[TestFixture]
public class GqlWritableSingleBindingLaws : IBindingLaws<TestUser>
{
  private readonly UsersClient _client = new();

  protected override IBinding<TestUser> CreateBinding() =>
    Item.Of<TestUser>("First")
      .Bind(b =>
        b.Using<UsersClient>()
          .GqlSingle((c, ct) => c.GetFirst(ct), r => r.User!)
          .WithMutation(
            (c, user, ct) =>
            {
              c.Users[0] = user;
              return c.Rename(user, ct);
            }
          )
      )
      .Binding!;

  protected override BindingContext Context => GqlLawContext.With(_client);

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["Endpoint"] = "https://example.com/graphql" };

  protected override IEnumerable<TestUser> SampleValues() =>
    [new TestUser { Id = 1, Name = "alicia" }];
}
