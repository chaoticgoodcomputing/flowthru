# Flowthru.Extensions.GQL

Read and write Flowthru Catalog Items against a GraphQL API through a StrawberryShake client.
Declare an Item from a query operation and a projection (`result -> rows`), and a Flow loads
typed rows from the API the same way it loads them from a file. Single-item, collection,
paginated (Relay cursor or offset), and deferred query handles are all supported, and a single
item can be made read/write by supplying a mutation delegate.

[![coverage](https://codecov.io/gh/chaoticgoodcomputing/flowthru/branch/main/graph/badge.svg?component=flowthru_extensions_gql)](https://codecov.io/gh/chaoticgoodcomputing/flowthru)

## Mental model

This bridges a [StrawberryShake](https://chillicream.com/docs/strawberryshake) client into the
Catalog. Bring everything StrawberryShake gives you — generated operation types, an
`IOperationResult<TResult>` per query, your `.graphql` documents. The extension brings no client
of its own: you wire your StrawberryShake client in DI as usual and pass its operation delegates
to the Item. An Item is a named handle on a query — the load executes the operation and the
`selectData` projection pulls your rows out of the result envelope. Use `GqlDeferred` when a step
should decide when to fire the network call (it materialises via `.ToList()`).

## Install

```bash
dotnet add package Flowthru.Extensions.GQL
```

Wire your StrawberryShake client in DI, then declare a GQL-backed Item from its operations:

```csharp
// Host wiring — your generated StrawberryShake client, configured as usual.
services
    .AddSpaceflightsClient()
    .ConfigureHttpClient(c => c.BaseAddress = new Uri("https://api.example.com/graphql"));

// In the Catalog — a deferred query handle; the consuming step calls .ToList()
// to fire the GetCompanies operation against the server. The client is
// resolved from DI when the item binds, so the catalog takes no constructor
// arguments.
public IItem<GqlQuery<IGetCompaniesResult, IGetCompanies_Companies>> Companies =>
    Declare(Item.Of<GqlQuery<IGetCompaniesResult, IGetCompanies_Companies>>("GQLCompanies")
        .Bind(b => b.Using<ISpaceflightsClient>()
            .GqlDeferred(
                (client, ct) => client.GetCompanies.ExecuteAsync(ct),
                r => r.Companies)
            .AllowEmpty()));
```

`b.Using<TClient>()` names the client; `.Gql(...)`, `.GqlSingle(...)` and `.GqlDeferred(...)` pick
the shape, and each operation delegate receives the client. Register the client as a singleton:
the catalog resolves it once, when it binds the item.

`UseGql()` is the opt-in scheduler gate for rate-limited endpoints — pair it with
`.WithConcurrency(...)` on the binding to cap concurrent calls to an endpoint when running at
`Parallelism > 1`.

Checking an Item asks the endpoint. The item's `Exists()` and the read-side built-in checks
("should exist", which every item runs, and `.CheckConformsToSchema()`) run the query, a deferred handle's too, so
pre-flight and `flowthru check` send it to the API. `Exists()` is `false` when the endpoint
answers with no data. Flowthru runs a query whenever it needs an answer because a GraphQL query
must not change data: keeping queries free of side effects is the endpoint's job. Write through
a mutation.
