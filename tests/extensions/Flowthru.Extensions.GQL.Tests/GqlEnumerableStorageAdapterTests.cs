using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Gql;
using Flowthru.Extensions.GQL.Tests.Fixtures;
using Flowthru.Prelude;
using StrawberryShake;

namespace Flowthru.Extensions.GQL.Tests;

/// <summary>
/// Unit tests for <see cref="GqlEnumerableStorageAdapter{TResult,T}"/> —
/// non-paginated, Relay cursor-paginated, and offset-paginated
/// collection adapters.
/// </summary>
[TestFixture]
public class GqlEnumerableStorageAdapterTests
{
  private static readonly TestUser[] Users =
  {
    new() { Id = 1, Name = "Alice" },
    new() { Id = 2, Name = "Bob" },
    new() { Id = 3, Name = "Carol" },
  };

  // ── Traits ────────────────────────────────────────────────────────────

  [Test]
  public void Traits_AreReadOnly()
  {
    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      queryFunc: _ =>
        Task.FromResult<IOperationResult<TestPagedResult>>(
          StubOperationResult<TestPagedResult>.Success(new TestPagedResult { Nodes = Users })
        ),
      selectData: r => r.Nodes
    );

    Assert.That(adapter.Traits.CanWrite, Is.False);
    Assert.That(adapter.Traits.IsPersistent, Is.False);
  }

  // ── Save — always fails ───────────────────────────────────────────────

  [Test]
  public async Task Save_AlwaysFails()
  {
    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      queryFunc: _ =>
        Task.FromResult<IOperationResult<TestPagedResult>>(
          StubOperationResult<TestPagedResult>.Success(new TestPagedResult { Nodes = Users })
        ),
      selectData: r => r.Nodes
    );

    var result = await adapter.Save(Users).Run();
    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
  }

  // ── Non-paginated ─────────────────────────────────────────────────────

  [Test]
  public async Task Load_NonPaginated_ReturnsAllItems()
  {
    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      queryFunc: _ =>
        Task.FromResult<IOperationResult<TestPagedResult>>(
          StubOperationResult<TestPagedResult>.Success(new TestPagedResult { Nodes = Users })
        ),
      selectData: r => r.Nodes
    );

    var result = await adapter.Load().Run();
    var data = ((EffResult<IEnumerable<TestUser>>.Success)result).Value.ToList();
    Assert.That(data, Has.Count.EqualTo(3));
    Assert.That(data.Select(u => u.Id), Is.EquivalentTo(new[] { 1, 2, 3 }));
  }

  [Test]
  public async Task Load_NonPaginated_EmptyDisallowed_FailsWithExternalError()
  {
    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      queryFunc: _ =>
        Task.FromResult<IOperationResult<TestPagedResult>>(
          StubOperationResult<TestPagedResult>.Success(
            new TestPagedResult { Nodes = Array.Empty<TestUser>() }
          )
        ),
      selectData: r => r.Nodes,
      allowEmptyData: false
    );

    var result = await adapter.Load().Run();
    Assert.That(result, Is.InstanceOf<EffResult<IEnumerable<TestUser>>.Failure>());
  }

  [Test]
  public async Task Load_NonPaginated_EmptyAllowed_ReturnsEmpty()
  {
    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      queryFunc: _ =>
        Task.FromResult<IOperationResult<TestPagedResult>>(
          StubOperationResult<TestPagedResult>.Success(
            new TestPagedResult { Nodes = Array.Empty<TestUser>() }
          )
        ),
      selectData: r => r.Nodes,
      allowEmptyData: true
    );

    var result = await adapter.Load().Run();
    var data = ((EffResult<IEnumerable<TestUser>>.Success)result).Value.ToList();
    Assert.That(data, Is.Empty);
  }

  // ── Relay paginated ───────────────────────────────────────────────────

  [Test]
  public async Task Load_RelayPaginated_IteratesAcrossPages()
  {
    // Three pages: [Alice, Bob], [Carol], terminate
    var pages = new (TestUser[], string?, bool)[]
    {
      (new[] { Users[0], Users[1] }, "cursor-1", true),
      (new[] { Users[2] }, "cursor-2", false),
    };

    var pageIndex = 0;
    Task<IOperationResult<TestPagedResult>> Query(
      string? cursor,
      int pageSize,
      CancellationToken ct
    )
    {
      var (nodes, end, hasNext) = pages[pageIndex++];
      return Task.FromResult<IOperationResult<TestPagedResult>>(
        StubOperationResult<TestPagedResult>.Success(
          new TestPagedResult
          {
            Nodes = nodes,
            PageInfo = new StubPageInfo { HasNextPage = hasNext, EndCursor = end },
          }
        )
      );
    }

    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      pagedQueryFunc: Query,
      pagination: Pagination.Relay<TestPagedResult, TestUser>(
        getNodes: r => r.Nodes,
        getPageInfo: r => r.PageInfo is { } pi ? new PageInfo(pi.HasNextPage, pi.EndCursor) : null
      ),
      pageSize: 2
    );

    var result = await adapter.Load().Run();
    var data = ((EffResult<IEnumerable<TestUser>>.Success)result).Value.ToList();
    Assert.That(data, Has.Count.EqualTo(3));
    Assert.That(pageIndex, Is.EqualTo(2), "Adapter should iterate exactly two pages.");
  }

  [Test]
  public async Task Load_RelayPaginated_ErrorMidStream_FailsWithExternalError()
  {
    var pageIndex = 0;
    Task<IOperationResult<TestPagedResult>> Query(
      string? cursor,
      int pageSize,
      CancellationToken ct
    )
    {
      pageIndex++;
      if (pageIndex == 2)
      {
        return Task.FromResult<IOperationResult<TestPagedResult>>(
          StubOperationResult<TestPagedResult>.WithErrors("boom on page 2")
        );
      }
      return Task.FromResult<IOperationResult<TestPagedResult>>(
        StubOperationResult<TestPagedResult>.Success(
          new TestPagedResult
          {
            Nodes = new[] { Users[0] },
            PageInfo = new StubPageInfo { HasNextPage = true, EndCursor = "c" },
          }
        )
      );
    }

    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      pagedQueryFunc: Query,
      pagination: Pagination.Relay<TestPagedResult, TestUser>(
        getNodes: r => r.Nodes,
        getPageInfo: r => r.PageInfo is { } pi ? new PageInfo(pi.HasNextPage, pi.EndCursor) : null
      ),
      pageSize: 1
    );

    var result = await adapter.Load().Run();
    Assert.That(result, Is.InstanceOf<EffResult<IEnumerable<TestUser>>.Failure>());
  }

  [TestCase(null, 1)]
  [TestCase("stuck", 2)]
  public async Task Load_RelayPaginated_CursorDoesNotAdvance_FailsWithNoProgressError(
    string? stuckCursor,
    int expectedRequests
  )
  {
    var requests = 0;
    Task<IOperationResult<TestPagedResult>> Query(
      string? cursor,
      int pageSize,
      CancellationToken ct
    )
    {
      if (++requests > 50)
        throw new InvalidOperationException("Fake server: adapter kept paging past 50 requests.");
      return Task.FromResult<IOperationResult<TestPagedResult>>(
        StubOperationResult<TestPagedResult>.Success(
          new TestPagedResult
          {
            Nodes = new[] { Users[0] },
            PageInfo = new StubPageInfo { HasNextPage = true, EndCursor = stuckCursor },
          }
        )
      );
    }

    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      pagedQueryFunc: Query,
      pagination: Pagination.Relay<TestPagedResult, TestUser>(
        getNodes: r => r.Nodes,
        getPageInfo: r => r.PageInfo is { } pi ? new PageInfo(pi.HasNextPage, pi.EndCursor) : null
      ),
      pageSize: 1
    );

    var result = await adapter.Load().Run();

    Assert.That(result, Is.InstanceOf<EffResult<IEnumerable<TestUser>>.Failure>());
    var error = ((EffResult<IEnumerable<TestUser>>.Failure)result).Error.ToString();
    Assert.That(error, Does.Contain("made no progress"));
    Assert.That(requests, Is.EqualTo(expectedRequests));
  }

  // ── Offset paginated ──────────────────────────────────────────────────

  [Test]
  public async Task Load_OffsetPaginated_IteratesUntilTotalReached()
  {
    var pageIndex = 0;
    Task<IOperationResult<TestPagedResult>> Query(int offset, int limit, CancellationToken ct)
    {
      var page = pageIndex switch
      {
        0 => new TestPagedResult { Nodes = new[] { Users[0], Users[1] }, Total = 3 },
        _ => new TestPagedResult { Nodes = new[] { Users[2] }, Total = 3 },
      };
      pageIndex++;
      return Task.FromResult<IOperationResult<TestPagedResult>>(
        StubOperationResult<TestPagedResult>.Success(page)
      );
    }

    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      pagedQueryFunc: Query,
      pagination: Pagination.Offset<TestPagedResult, TestUser>(
        getItems: r => r.Nodes,
        getTotal: r => r.Total
      ),
      pageSize: 2
    );

    var result = await adapter.Load().Run();
    var data = ((EffResult<IEnumerable<TestUser>>.Success)result).Value.ToList();
    Assert.That(data, Has.Count.EqualTo(3));
    Assert.That(pageIndex, Is.EqualTo(2));
  }

  [Test]
  public async Task Load_OffsetPaginated_ServerCapsPagesWithTotal_ReturnsEveryRow()
  {
    var server = new FakeOffsetServer(Roster(5), serverCap: 2, reportTotal: true);

    var data = LoadedRows(await OffsetAdapter(server, pageSize: 3).Load().Run());

    Assert.That(data.Select(u => u.Id), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
    Assert.That(server.Offsets, Is.EqualTo(new[] { 0, 2, 4 }));
  }

  [Test]
  public async Task Load_OffsetPaginated_ServerCapsPagesWithoutTotal_ReadsPastShortPagesUntilEmpty()
  {
    var server = new FakeOffsetServer(Roster(5), serverCap: 2, reportTotal: false);

    var data = LoadedRows(await OffsetAdapter(server, pageSize: 3).Load().Run());

    Assert.That(data.Select(u => u.Id), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
    Assert.That(
      server.Offsets,
      Is.EqualTo(new[] { 0, 2, 4, 5 }),
      "A short page is not end-of-data without a total; one trailing empty page confirms it."
    );
  }

  [Test]
  public async Task Load_OffsetPaginated_ExactMultipleWithTotal_StopsAtTotal()
  {
    var server = new FakeOffsetServer(Roster(4), reportTotal: true);

    var data = LoadedRows(await OffsetAdapter(server, pageSize: 2).Load().Run());

    Assert.That(data.Select(u => u.Id), Is.EqualTo(new[] { 1, 2, 3, 4 }));
    Assert.That(server.Offsets, Is.EqualTo(new[] { 0, 2 }));
  }

  [Test]
  public async Task Load_OffsetPaginated_ExactMultipleWithoutTotal_StopsOnEmptyPage()
  {
    var server = new FakeOffsetServer(Roster(4), reportTotal: false);

    var data = LoadedRows(await OffsetAdapter(server, pageSize: 2).Load().Run());

    Assert.That(data.Select(u => u.Id), Is.EqualTo(new[] { 1, 2, 3, 4 }));
    Assert.That(server.Offsets, Is.EqualTo(new[] { 0, 2, 4 }));
  }

  [Test]
  public async Task Load_OffsetPaginated_EmptyFirstPageDisallowed_Fails()
  {
    var server = new FakeOffsetServer(Array.Empty<TestUser>(), reportTotal: true);

    var result = await OffsetAdapter(server, pageSize: 2, allowEmptyData: false).Load().Run();

    Assert.That(result, Is.InstanceOf<EffResult<IEnumerable<TestUser>>.Failure>());
    Assert.That(server.Offsets, Is.EqualTo(new[] { 0 }));
  }

  [Test]
  public async Task Load_OffsetPaginated_EmptyFirstPageAllowed_ReturnsEmpty()
  {
    var server = new FakeOffsetServer(Array.Empty<TestUser>(), reportTotal: false);

    var data = LoadedRows(
      await OffsetAdapter(server, pageSize: 2, allowEmptyData: true).Load().Run()
    );

    Assert.That(data, Is.Empty);
    Assert.That(server.Offsets, Is.EqualTo(new[] { 0 }));
  }

  [Test]
  public async Task Load_OffsetPaginated_ServerIgnoresOffsetWithoutTotal_FailsAfterThreeIdenticalPages()
  {
    var server = new FakeOffsetServer(Roster(5), reportTotal: false, ignoresOffset: true);

    var result = await OffsetAdapter(server, pageSize: 2).Load().Run();

    Assert.That(result, Is.InstanceOf<EffResult<IEnumerable<TestUser>>.Failure>());
    var error = ((EffResult<IEnumerable<TestUser>>.Failure)result).Error.ToString();
    Assert.That(error, Does.Contain("offset 4").And.Contain("same items"));
    Assert.That(server.Offsets, Is.EqualTo(new[] { 0, 2, 4 }));
  }

  [Test]
  public async Task Load_OffsetPaginated_ServerIgnoresOffsetWithTotal_FailsWhenTheTotalIsOvershot()
  {
    var server = new FakeOffsetServer(Roster(5), reportTotal: true, ignoresOffset: true);

    var result = await OffsetAdapter(server, pageSize: 2).Load().Run();

    Assert.That(result, Is.InstanceOf<EffResult<IEnumerable<TestUser>>.Failure>());
    var error = ((EffResult<IEnumerable<TestUser>>.Failure)result).Error.ToString();
    Assert.That(error, Does.Contain("offset 4").And.Contain("more than the total of 5"));
    Assert.That(server.Offsets, Is.EqualTo(new[] { 0, 2, 4 }));
  }

  [TestCase(false)]
  [TestCase(true)]
  public async Task Load_OffsetPaginated_TwoIdenticalConsecutivePages_LoadsEveryRow(
    bool reportTotal
  )
  {
    var repeated = new TestUser { Id = 1, Name = "User1" };
    var other = new TestUser { Id = 2, Name = "User2" };
    var server = new FakeOffsetServer([repeated, repeated, other], reportTotal: reportTotal);

    var data = LoadedRows(await OffsetAdapter(server, pageSize: 1).Load().Run());

    Assert.That(data, Is.EqualTo(new[] { repeated, repeated, other }));
  }

  // ── Exists ────────────────────────────────────────────────────────────

  [Test]
  public async Task Exists_NetworkFailure_ReturnsFalse()
  {
    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      queryFunc: _ => throw new HttpRequestException("Endpoint unreachable"),
      selectData: r => r.Nodes
    );

    var result = await adapter.Exists().Run();
    Assert.That(((EffResult<bool>.Success)result).Value, Is.False);
  }

  // ── ProbeSample ────────────────────────────────────────────────────

  [Test]
  public async Task ProbeSample_NetworkFailure_ReportsNotFound()
  {
    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      queryFunc: _ => throw new HttpRequestException("Endpoint unreachable"),
      selectData: r => r.Nodes
    );

    var result = await adapter.ProbeSample(0).Run();
    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(validation.HasErrors, Is.True);
    Assert.That(validation.Errors[0].ErrorType, Is.EqualTo(ValidationErrorType.NotFound));
  }

  [Test]
  public async Task ProbeSample_RelayPaginated_UsesProbeSizeOne()
  {
    int? observedPageSize = null;
    Task<IOperationResult<TestPagedResult>> Query(
      string? cursor,
      int pageSize,
      CancellationToken ct
    )
    {
      observedPageSize ??= pageSize;
      return Task.FromResult<IOperationResult<TestPagedResult>>(
        StubOperationResult<TestPagedResult>.Success(
          new TestPagedResult
          {
            Nodes = new[] { Users[0] },
            PageInfo = new StubPageInfo { HasNextPage = false, EndCursor = null },
          }
        )
      );
    }

    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      pagedQueryFunc: Query,
      pagination: Pagination.Relay<TestPagedResult, TestUser>(
        getNodes: r => r.Nodes,
        getPageInfo: r => r.PageInfo is { } pi ? new PageInfo(pi.HasNextPage, pi.EndCursor) : null
      ),
      pageSize: 100
    );

    await adapter.ProbeSample(sampleSize: 0).Run();
    Assert.That(
      observedPageSize,
      Is.EqualTo(1),
      "ProbeSample should issue a probe with pageSize=1, ignoring the configured pageSize."
    );
  }

  // ── ProbeAllRows ───────────────────────────────────────────────────────

  [Test]
  public async Task ProbeAllRows_HappyPath_Succeeds()
  {
    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      queryFunc: _ =>
        Task.FromResult<IOperationResult<TestPagedResult>>(
          StubOperationResult<TestPagedResult>.Success(new TestPagedResult { Nodes = Users })
        ),
      selectData: r => r.Nodes
    );

    var result = await adapter.ProbeAllRows().Run();
    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(validation.IsValid, Is.True);
  }

  [Test]
  public async Task ProbeAllRows_LoadFails_ReportsInspectionFailure()
  {
    var adapter = new GqlEnumerableStorageAdapter<TestPagedResult, TestUser>(
      label: "users",
      queryFunc: _ =>
        Task.FromResult<IOperationResult<TestPagedResult>>(
          StubOperationResult<TestPagedResult>.WithErrors("server error")
        ),
      selectData: r => r.Nodes
    );

    var result = await adapter.ProbeAllRows().Run();
    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(validation.HasErrors, Is.True);
    Assert.That(validation.Errors[0].ErrorType, Is.EqualTo(ValidationErrorType.InspectionFailure));
  }

  // ── Offset-pagination fakes ───────────────────────────────────────────

  private static TestUser[] Roster(int count) =>
    Enumerable.Range(1, count).Select(i => new TestUser { Id = i, Name = $"User{i}" }).ToArray();

  private static List<TestUser> LoadedRows(EffResult<IEnumerable<TestUser>> result) =>
    result switch
    {
      EffResult<IEnumerable<TestUser>>.Success s => s.Value.ToList(),
      EffResult<IEnumerable<TestUser>>.Failure f => throw new AssertionException(
        $"Load failed: {f.Error}"
      ),
      _ => throw new AssertionException($"Unexpected result: {result}"),
    };

  private static GqlEnumerableStorageAdapter<TestPagedResult, TestUser> OffsetAdapter(
    FakeOffsetServer server,
    int pageSize,
    bool allowEmptyData = false
  ) =>
    new(
      label: "users",
      pagedQueryFunc: server.Query,
      pagination: Pagination.Offset<TestPagedResult, TestUser>(
        getItems: r => r.Nodes,
        getTotal: r => r.Total
      ),
      pageSize: pageSize,
      allowEmptyData: allowEmptyData
    );

  /// <summary>
  /// An offset-paginated GraphQL source that serves <c>rows[offset..]</c>,
  /// returning at most <c>min(limit, serverCap)</c> items per page, the way
  /// a server enforcing its own maximum page size does.
  /// </summary>
  private sealed class FakeOffsetServer(
    IReadOnlyList<TestUser> rows,
    int serverCap = int.MaxValue,
    bool reportTotal = true,
    bool ignoresOffset = false
  )
  {
    public List<int> Offsets { get; } = new();

    public Task<IOperationResult<TestPagedResult>> Query(
      int offset,
      int limit,
      CancellationToken ct
    )
    {
      Offsets.Add(offset);
      if (Offsets.Count > 50)
        throw new InvalidOperationException("Fake server: adapter kept paging past 50 requests.");

      var start = ignoresOffset ? 0 : offset;
      var page = rows.Skip(start).Take(Math.Min(limit, serverCap)).ToList();
      return Task.FromResult<IOperationResult<TestPagedResult>>(
        StubOperationResult<TestPagedResult>.Success(
          new TestPagedResult { Nodes = page, Total = reportTotal ? rows.Count : null }
        )
      );
    }
  }
}
