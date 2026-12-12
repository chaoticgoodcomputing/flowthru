using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Gql;
using Flowthru.Extensions.GQL.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.GQL.Tests.Laws;

/// <summary>
/// Runs <see cref="IAndLaws"/> against every GraphQL store binding, each of
/// which fills both halves itself.
/// </summary>
[LawsSubject(typeof(GqlSingleBinding<,,>))]
[LawsSubject(typeof(GqlCollectionBinding<,,>))]
[LawsSubject(typeof(GqlRelayBinding<,,>))]
[LawsSubject(typeof(GqlOffsetBinding<,,>))]
[LawsSubject(typeof(GqlDeferredBinding<,,>))]
[LawsSubject(typeof(GqlFilteredDeferredBinding<,,,>))]
[LawsSubject(typeof(GqlWritableSingleBinding<,,>))]
[TestFixtureSource(nameof(Subjects))]
public class GqlBindingAndLaws(string subject) : IAndLaws
{
  private static readonly RelayPaginationStrategy<TestPagedResult, TestUser> Relay =
    Pagination.Relay<TestPagedResult, TestUser>(
      r => r.Nodes,
      r => r.PageInfo is { } p ? new PageInfo(p.HasNextPage, p.EndCursor) : null
    );

  private static readonly OffsetPaginationStrategy<TestPagedResult, TestUser> Offset =
    Pagination.Offset<TestPagedResult, TestUser>(r => r.Nodes, r => r.Total);

  private static readonly Dictionary<string, Func<object>> Factories =
    new()
    {
      ["GqlSingleBinding"] = () =>
        Item.Of<TestUser>("First")
          .Bind(b => b.Using<UsersClient>().GqlSingle((c, ct) => c.GetFirst(ct), r => r.User!))
          .Binding!,
      ["GqlWritableSingleBinding"] = () =>
        Item.Of<TestUser>("First")
          .Bind(b =>
            b.Using<UsersClient>()
              .GqlSingle((c, ct) => c.GetFirst(ct), r => r.User!)
              .WithMutation((c, user, ct) => c.Rename(user, ct))
          )
          .Binding!,
      ["GqlCollectionBinding"] = () =>
        Item.Of<IEnumerable<TestUser>>("Users")
          .Bind(b => b.Using<UsersClient>().Gql((c, ct) => c.GetUsers(ct), r => r.Nodes))
          .Binding!,
      ["GqlRelayBinding"] = () =>
        Item.Of<IEnumerable<TestUser>>("Users")
          .Bind(b =>
            b.Using<UsersClient>().Gql((c, after, n, ct) => c.GetPage(after, n, ct), Relay)
          )
          .Binding!,
      ["GqlOffsetBinding"] = () =>
        Item.Of<IEnumerable<TestUser>>("Users")
          .Bind(b =>
            b.Using<UsersClient>().Gql((c, skip, take, ct) => c.GetOffset(skip, take, ct), Offset)
          )
          .Binding!,
      ["GqlDeferredBinding"] = () =>
        Item.Of<GqlQuery<TestPagedResult, TestUser>>("DeferredUsers")
          .Bind(b => b.Using<UsersClient>().GqlDeferred((c, ct) => c.GetUsers(ct), r => r.Nodes))
          .Binding!,
      ["GqlFilteredDeferredBinding"] = () =>
        Item.Of<GqlQuery<NameFilter, TestPagedResult, TestUser>>("FilteredUsers")
          .Bind(b =>
            b.Using<UsersClient>()
              .GqlDeferred((c, filter, ct) => c.GetUsersNamed(filter, ct), r => r.Nodes)
          )
          .Binding!,
    };

  public static IEnumerable<string> Subjects => Factories.Keys;

  protected override object CreateSubject() => Factories[subject]();
}
