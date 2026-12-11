using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.Gql;
using Flowthru.Extensions.GQL.Tests.Fixtures;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.Gql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StrawberryShake;

namespace Flowthru.Extensions.GQL.Tests;

/// <summary>
/// Stand-in for a StrawberryShake client registered in DI: its operations
/// answer from an in-memory list.
/// </summary>
public sealed class UsersClient
{
  public List<TestUser> Users { get; } =
    [
      new TestUser { Id = 1, Name = "alice" },
      new TestUser { Id = 2, Name = "bob" },
      new TestUser { Id = 3, Name = "carol" },
    ];

  public List<TestUser> Mutated { get; } = [];

  public Task<IOperationResult<TestPagedResult>> GetUsersNamed(
    NameFilter? filter,
    CancellationToken ct
  ) =>
    Task.FromResult<IOperationResult<TestPagedResult>>(
      StubOperationResult<TestPagedResult>.Success(
        new TestPagedResult
        {
          Nodes = Users.Where(u => filter is null || u.Name.StartsWith(filter.Prefix)).ToList(),
        }
      )
    );

  public Task<IOperationResult<TestPagedResult>> GetUsers(CancellationToken ct) =>
    Task.FromResult<IOperationResult<TestPagedResult>>(
      StubOperationResult<TestPagedResult>.Success(new TestPagedResult { Nodes = Users })
    );

  public Task<IOperationResult<TestSingleResult>> GetFirst(CancellationToken ct) =>
    Task.FromResult<IOperationResult<TestSingleResult>>(
      StubOperationResult<TestSingleResult>.Success(new TestSingleResult { User = Users[0] })
    );

  public Task<IOperationResult<TestPagedResult>> GetPage(
    string? after,
    int first,
    CancellationToken ct
  )
  {
    var start = after is null ? 0 : int.Parse(after);
    var nodes = Users.Skip(start).Take(first).ToList();
    var next = start + nodes.Count;
    return Task.FromResult<IOperationResult<TestPagedResult>>(
      StubOperationResult<TestPagedResult>.Success(
        new TestPagedResult
        {
          Nodes = nodes,
          PageInfo = new StubPageInfo
          {
            HasNextPage = next < Users.Count,
            EndCursor = next.ToString(),
          },
        }
      )
    );
  }

  public Task<IOperationResult<TestPagedResult>> GetOffset(
    int skip,
    int take,
    CancellationToken ct
  ) =>
    Task.FromResult<IOperationResult<TestPagedResult>>(
      StubOperationResult<TestPagedResult>.Success(
        new TestPagedResult { Nodes = Users.Skip(skip).Take(take).ToList(), Total = Users.Count }
      )
    );

  public Task<IOperationResult> Rename(TestUser user, CancellationToken ct)
  {
    Mutated.Add(user);
    return Task.FromResult<IOperationResult>(
      StubOperationResult<TestSingleResult>.Success(new TestSingleResult { User = user })
    );
  }
}

/// <summary>A typed filter a step applies to a deferred query.</summary>
public sealed record NameFilter(string Prefix);

/// <summary>
/// <c>.Bind(b =&gt; b.Using&lt;TClient&gt;().Gql(…))</c> describes a
/// GraphQL item whose operations take the client from DI, resolved only when
/// the item binds.
/// </summary>
[TestFixture]
[Category("Gql")]
public class GqlBindingTests
{
  private static readonly RelayPaginationStrategy<TestPagedResult, TestUser> Relay =
    Pagination.Relay<TestPagedResult, TestUser>(
      r => r.Nodes,
      r => r.PageInfo is { } p ? new PageInfo(p.HasNextPage, p.EndCursor) : null
    );

  private static readonly OffsetPaginationStrategy<TestPagedResult, TestUser> Offset =
    Pagination.Offset<TestPagedResult, TestUser>(r => r.Nodes, r => r.Total);

  public sealed class GqlCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestUser>> Users =>
      Declare(
        Item.Of<IEnumerable<TestUser>>("Users")
          .Bind(b => b.Using<UsersClient>().Gql((c, ct) => c.GetUsers(ct), r => r.Nodes))
      );

    public IItem<TestUser> First =>
      Declare(
        Item.Of<TestUser>("First")
          .Bind(b =>
            b.Using<UsersClient>()
              .GqlSingle((c, ct) => c.GetFirst(ct), r => r.User!)
              .WithMutation((c, user, ct) => c.Rename(user, ct))
          )
      );

    public IItem<IEnumerable<TestUser>> RelayUsers =>
      Declare(
        Item.Of<IEnumerable<TestUser>>("RelayUsers")
          .Bind(b =>
            b.Using<UsersClient>()
              .Gql((c, after, n, ct) => c.GetPage(after, n, ct), Relay)
              .WithPageSize(2)
          )
      );

    public IItem<IEnumerable<TestUser>> OffsetUsers =>
      Declare(
        Item.Of<IEnumerable<TestUser>>("OffsetUsers")
          .Bind(b =>
            b.Using<UsersClient>()
              .Gql((c, skip, take, ct) => c.GetOffset(skip, take, ct), Offset)
              .WithPageSize(2)
          )
      );

    public IItem<GqlQuery<TestPagedResult, TestUser>> DeferredUsers =>
      Declare(
        Item.Of<GqlQuery<TestPagedResult, TestUser>>("DeferredUsers")
          .Bind(b => b.Using<UsersClient>().GqlDeferred((c, ct) => c.GetUsers(ct), r => r.Nodes))
      );

    public IItem<GqlQuery<NameFilter, TestPagedResult, TestUser>> FilteredUsers =>
      Declare(
        Item.Of<GqlQuery<NameFilter, TestPagedResult, TestUser>>("FilteredUsers")
          .Bind(b =>
            b.Using<UsersClient>()
              .GqlDeferred((c, filter, ct) => c.GetUsersNamed(filter, ct), r => r.Nodes)
          )
      );

    public IItem<IEnumerable<TestUser>> NoUsers =>
      Declare(
        Item.Of<IEnumerable<TestUser>>("NoUsers")
          .Bind(b =>
            b.Using<UsersClient>().Gql((c, ct) => c.GetUsers(ct), r => r.Nodes!.Where(_ => false))
          )
      );
  }

  private static ServiceProvider Host(UsersClient client)
  {
    var services = new ServiceCollection();
    services.AddSingleton(client);
    services.AddFlowthru(b => b.RegisterCatalog<GqlCatalog>());
    return services.BuildServiceProvider();
  }

  private static T Value<T>(EffResult<T> result) =>
    result is EffResult<T>.Success s
      ? s.Value
      : throw new AssertionException($"Expected success, got {result}");

  private static IEnumerable<string> Names(IEnumerable<TestUser> users) =>
    users.Select(u => u.Name);

  // ── Description: inspectable, no services ─────────────────────────────

  [Test]
  public void Description_NamesTheClient_WithoutResolvingIt()
  {
    var binding = Item.Of<IEnumerable<TestUser>>("Users")
      .Bind(b => b.Using<UsersClient>().Gql((c, ct) => c.GetUsers(ct), r => r.Nodes).AllowEmpty())
      .Binding!;

    Assert.That(binding.Format, Is.EqualTo("gql"));
    Assert.That(binding.Values["AllowEmpty"], Is.EqualTo("true"));
    Assert.That(
      binding.ServiceDependencies,
      Is.EqualTo(new[] { ServiceDependency.Of<UsersClient>() })
    );
  }

  [Test]
  public void AGraphQLItem_IsAStoreWithNoCapabilities()
  {
    var binding = Item.Of<IEnumerable<TestUser>>("Users")
      .Bind(b => b.Using<UsersClient>().Gql((c, ct) => c.GetUsers(ct), r => r.Nodes))
      .Binding!;

    Assert.That(binding, Is.InstanceOf<IBinding<IEnumerable<TestUser>, object, object>>());
    Assert.That(binding, Is.Not.InstanceOf<IStreamableBinding<TestUser>>());
    Assert.That(binding, Is.Not.InstanceOf<IStagedWriteBinding<IEnumerable<TestUser>>>());
    Assert.That(binding, Is.Not.InstanceOf<IWritableMedium>());
  }

  // ── Round trip through a hosted catalog ───────────────────────────────

  [Test]
  public async Task EveryShape_LoadsThroughTheClientFromDI()
  {
    var client = new UsersClient();
    await using var sp = Host(client);
    var catalog = sp.GetRequiredService<GqlCatalog>();

    Assert.That(
      Names(Value(await catalog.Users.Load().Run())),
      Is.EqualTo(new[] { "alice", "bob", "carol" })
    );
    Assert.That(Value(await catalog.First.Load().Run()).Name, Is.EqualTo("alice"));
    Assert.That(
      Names(Value(await catalog.RelayUsers.Load().Run())),
      Is.EqualTo(new[] { "alice", "bob", "carol" })
    );
    Assert.That(
      Names(Value(await catalog.OffsetUsers.Load().Run())),
      Is.EqualTo(new[] { "alice", "bob", "carol" })
    );
    var deferred = Value(await catalog.DeferredUsers.Load().Run());
    Assert.That(Names(await deferred.ToListAsync()), Is.EqualTo(new[] { "alice", "bob", "carol" }));
  }

  [Test]
  public async Task DeferredWithAFilter_RunsTheQueryWithTheFilterTheStepApplies()
  {
    await using var sp = Host(new UsersClient());
    var catalog = sp.GetRequiredService<GqlCatalog>();

    var query = Value(await catalog.FilteredUsers.Load().Run());

    Assert.That(Names(await query.ToListAsync()), Is.EqualTo(new[] { "alice", "bob", "carol" }));
    Assert.That(
      Names(await query.WithFilter(new NameFilter("b")).ToListAsync()),
      Is.EqualTo(new[] { "bob" })
    );
  }

  [Test]
  public async Task Single_WithMutation_SavesThroughTheClient()
  {
    var client = new UsersClient();
    await using var sp = Host(client);
    var catalog = sp.GetRequiredService<GqlCatalog>();

    var save = await catalog.First.Save(new TestUser { Id = 1, Name = "alicia" }).Run();

    Assert.That(save, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => save.ToString());
    Assert.That(Names(client.Mutated), Is.EqualTo(new[] { "alicia" }));
  }

  [Test]
  public async Task Errors_NameTheItemLabel()
  {
    await using var sp = Host(new UsersClient());
    var catalog = sp.GetRequiredService<GqlCatalog>();

    var load = await catalog.NoUsers.Load().Run();

    Assert.That(load, Is.Not.InstanceOf<EffResult<IEnumerable<TestUser>>.Success>());
    Assert.That(load.ToString(), Does.Contain("NoUsers"));
  }

  // ── Options and configuration ─────────────────────────────────────────

  [Test]
  public void ConfiguredPageSize_OverridesTheCode()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Pages:PageSize"] = "25" }
      )
      .Build();
    var binding = Item.Of<IEnumerable<TestUser>>("Pages")
      .Bind(b => b.Using<UsersClient>().Gql((c, after, n, ct) => c.GetPage(after, n, ct), Relay))
      .Binding!;

    Assert.That(binding.Values["PageSize"], Is.EqualTo("100"));
    var resolved = new BindingContext(configuration: configuration).Resolve("Pages", binding);

    Assert.That(resolved.Values["PageSize"], Is.EqualTo("25"));
  }

  [TestCase("PageSize", "many")]
  [TestCase("PageSize", "0")]
  [TestCase("AllowEmpty", "perhaps")]
  [TestCase("MaxConcurrency", "-1")]
  public void ConfiguredOption_Malformed_NamesTheKey(string key, string value)
  {
    var binding = Item.Of<IEnumerable<TestUser>>("Pages")
      .Bind(b =>
        b.Using<UsersClient>().Gql((c, skip, take, ct) => c.GetOffset(skip, take, ct), Offset)
      )
      .Binding!;

    Assert.That(
      () => binding.WithValues(new Dictionary<string, string> { [key] = value }),
      Throws.InvalidOperationException.With.Message.Contain(key)
    );
  }

  [Test]
  public void WithConcurrency_ThrottlesTheEndpoint_KeyedByTheClientByDefault()
  {
    var services = new ServiceCollection().AddSingleton(new UsersClient()).BuildServiceProvider();

    var anchor = Item.Of<IEnumerable<TestUser>>("Users")
      .Bind(b =>
        b.Using<UsersClient>().Gql((c, ct) => c.GetUsers(ct), r => r.Nodes).WithConcurrency(4)
      );

    var item = TestItems.Bind(anchor, new BindingContext(services: services));

    var dependency = item
      .ServiceDependencies.OfType<ServiceDependency.External>()
      .Select(e => e.Cause)
      .OfType<GqlEndpointDependency>()
      .Single();
    Assert.That(anchor.Binding!.Values["MaxConcurrency"], Is.EqualTo("4"));
    Assert.That(dependency.Endpoint, Is.EqualTo(typeof(UsersClient).FullName));
    Assert.That(dependency.MaxConcurrency, Is.EqualTo(4));
  }

  [Test]
  public void WithConcurrency_TheDescriptionDeclaresTheEndpoint()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Users:MaxConcurrency"] = "2" }
      )
      .Build();
    var binding = Item.Of<IEnumerable<TestUser>>("Users")
      .Bind(b =>
        b.Using<UsersClient>()
          .Gql((c, ct) => c.GetUsers(ct), r => r.Nodes)
          .WithConcurrency(8, endpoint: "users-api")
      )
      .Binding!;
    var resolved = new BindingContext(configuration: configuration).Resolve("Users", binding);

    Assert.That(
      binding.ServiceDependencies,
      Is.EqualTo(
        new[]
        {
          ServiceDependency.Of<UsersClient>(),
          new ServiceDependency.External(new GqlEndpointDependency("users-api", 8)),
        }
      )
    );
    Assert.That(
      resolved.ServiceDependencies,
      Does.Contain(new ServiceDependency.External(new GqlEndpointDependency("users-api", 2)))
    );
  }

  [Test]
  public void ConfiguredMaxConcurrency_ThrottlesANamedEndpoint()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Users:MaxConcurrency"] = "2" }
      )
      .Build();
    var services = new ServiceCollection().AddSingleton(new UsersClient()).BuildServiceProvider();

    var item = TestItems.Bind(
      Item.Of<IEnumerable<TestUser>>("Users")
        .Bind(b =>
          b.Using<UsersClient>()
            .Gql((c, ct) => c.GetUsers(ct), r => r.Nodes)
            .WithConcurrency(8, endpoint: "users-api")
        ),
      new BindingContext(configuration: configuration, services: services)
    );

    var dependency = item
      .ServiceDependencies.OfType<ServiceDependency.External>()
      .Select(e => e.Cause)
      .OfType<GqlEndpointDependency>()
      .Single();
    Assert.That(dependency.Endpoint, Is.EqualTo("users-api"));
    Assert.That(dependency.MaxConcurrency, Is.EqualTo(2));
  }

  [Test]
  public void CreateAdapter_WithoutARegisteredClient_NamesIt()
  {
    var binding = Item.Of<TestUser>("First")
      .Bind(b => b.Using<UsersClient>().GqlSingle((c, ct) => c.GetFirst(ct), r => r.User!))
      .Binding!;
    var services = new ServiceCollection().BuildServiceProvider();

    Assert.That(
      () => binding.CreateAdapter(new BindingContext(services: services).ForItem("First")),
      Throws
        .InvalidOperationException.With.Message.Contain("UsersClient")
        .And.Message.Contain("First")
    );
  }

  [Test]
  public void AQuery_OnlyReads_AndWithMutation_GivesAWritableBinding()
  {
    var single =
      (GqlSingleBinding<TestSingleResult, TestUser, UsersClient>)
        Item.Of<TestUser>("First")
          .Bind(b =>
            b.Using<UsersClient>()
              .GqlSingle((c, ct) => c.GetFirst(ct), r => r.User!)
              .AllowEmpty()
              .WithConcurrency(2, "users")
          )
          .Binding!;
    var writable = single.WithMutation((c, user, ct) => c.Rename(user, ct));

    Assert.Multiple(() =>
    {
      Assert.That(
        single,
        Is.Not.InstanceOf<IWritableFormat>().And.Not.InstanceOf<IWritableMedium>()
      );
      Assert.That(writable, Is.InstanceOf<IWritableFormat>().And.InstanceOf<IWritableMedium>());
      // The options set before WithMutation carry over.
      Assert.That(
        (writable.AllowEmptyData, writable.MaxConcurrency, writable.Endpoint),
        Is.EqualTo((true, (int?)2, "users"))
      );
    });
  }
}
