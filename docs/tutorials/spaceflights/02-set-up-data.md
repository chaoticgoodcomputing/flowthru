---
title: Set Up Data
description: Add the Spaceflights datasets to your project, define a schema for each, and register catalog items that connect those schemas to the physical CSV and Excel files.
review: draft
---

This page explains how to add datasets to your project and register them in Flowthru's Catalog. You'll define schemas for each dataset and create catalog items that connect schemas to physical files.

## Project Datasets

The Spaceflights project uses three datasets:

- **`companies.csv`** - Space shuttle companies (location, fleet size, rating)
- **`reviews.csv`** - Customer reviews (comfort, cleanliness, price ratings)
- **`shuttles.xlsx`** - Spacecraft attributes (engine type, passenger capacity)

These files represent different formats you might encounter in real projects: CSV and Excel.

## Download the Data

First, start by downloading these three files. You can [find and download them](https://github.com/kedro-org/kedro-starters/tree/main/spaceflights-pandas/%7B%7B%20cookiecutter.repo_name%20%7D%7D/data/01_raw) from the Kedro Spaceflights starter.

The starter keeps all of its files together, which suits a project with one small Flow. Spaceflights has more data, so we'll sort it into numbered **layers**, starting with `01_Raw` for data exactly as we received it. Create that directory in your `data` directory, and put the files you downloaded in it:

```
Spaceflights
├── data/                      # Data files
    ├── 01_Raw/
        ├── companies.csv
        ├── reviews.csv
        ├── shuttles.xlsx
```

## Define Schemas

Great! We have some data — now, what do we do with it?

The first thing we need to do is take a look at the **schemas** of our data. Schemas are our way of keeping track, for each dataset:

1. What columns do we have? and
2. What type of data are in those columns?

Taking a look at the data, we have:

**companies.csv:**

| Column Name      | Data Type                 |
| ---------------- | ------------------------- |
| id               | ID as text                |
| company_rating   | Rating percentage as text |
| iata_approved    | Boolean flag as text      |
| company_location | Location as text          |

**reviews.csv:**

| Column Name          | Data Type            |
| -------------------- | -------------------- |
| id                   | ID as text           |
| company_id           | Company ID as text   |
| review_scores_rating | Rating score as text |

**shuttles.xlsx:**

| Column Name             | Data Type               |
| ----------------------- | ----------------------- |
| id                      | ID as text              |
| shuttle_location        | Location as text        |
| shuttle_type            | Type as text            |
| engine_type             | Engine type as text     |
| passenger_capacity      | Capacity number as text |
| crew                    | Crew count as text      |
| d_check_complete        | Boolean flag as text    |
| moon_clearance_complete | Boolean flag as text    |
| price                   | Price as text           |
| company_id              | Company ID as text      |

Notice that all fields are text — even numbers, percentages, and boolean flags. This is typical of raw data imports from CSV and Excel files. For now, our schemas will reflect that this is all text that needs to be processed.

### Company Schema

We'll go through the Company table schema step-by-step, as a reference for how all of the other schemas for this pipeline will be written.

First, we need to create the new schema file. The code has layers too, in `src/Spaceflights/Catalogs/`. Their names start with a `_` because they're also C# namespaces, which can't start with a number. Each layer has a `Schemas` directory for the schemas of its data, so for `companies.csv` we'll create one in the raw layer:

```
Spaceflights
├── src/
    ├── Spaceflights/
        ├── Catalogs/              # Data catalog and schemas
            ├── _01_Raw/
                ├── Schemas/
                    ├── CompanySchema.cs # New CompanySchema.cs file
```

Now that we have the file, we'll fill it in with the schema. For companies, the schema will look like:

<!-- flowthru:snippet:docs:schema-company:start -->
```csharp
using Flowthru.Data.Schema;

namespace Spaceflights.Catalogs._01_Raw.Schemas;

/// <summary>
/// Represents raw company data as imported from text files.
/// All fields are stored as strings pending parsing.
/// </summary>
[FlowthruSchema]
public partial record CompanySchema
{
  /// <summary>
  /// Unique identifier for the company.
  /// </summary>
  [SerializedLabel("id")]
  public string Id { get; init; } = null!;

  /// <summary>
  /// Company rating as a percentage string (e.g., "90%").
  /// </summary>
  [SerializedLabel("company_rating")]
  public string CompanyRating { get; init; } = null!;

  /// <summary>
  /// IATA approval status as a string flag ("t" for true, "f" for false).
  /// </summary>
  [SerializedLabel("iata_approved")]
  public string IataApproved { get; init; } = null!;

  /// <summary>
  /// Geographic location of the company.
  /// </summary>
  [SerializedLabel("company_location")]
  public string CompanyLocation { get; init; } = null!;
}
```
_(source: [`Spaceflights/CompanySchema.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/Spaceflights/src/Spaceflights/Catalogs/_01_Raw/Schemas/CompanySchema.cs))_
<!-- flowthru:snippet:docs:schema-company:end -->

Let's go through what we've done here, step by step.

1. `record CompanySchema` defines how we reference data that has this shape in other places in the application. Whenever you're working with any data that has these columns, and these data types, we can say that data is a piece of `CompanySchema` data.
2. In your code, you may not always want to reference a column by its name in the file. After all, you're not working with CSVs by hand — you're using C#! The `[SerializedLabel]` attribute lets us define which column in the original file each property maps to.
3. For each column, we declare its **type** and the name we'll use to reference it in our code later. `public string CompanyRating` tells C#, and our future selves writing Steps, that `CompanyRating` is a string. (The `= null!` initializer tells the compiler these required fields are populated during deserialization.)

### Review & Shuttles Schemas

We'll take the process we did for the CompanySchema and repeat it for the Reviews and Shuttles tables, creating:

- `src/Spaceflights/Catalogs/_01_Raw/Schemas/ReviewSchema.cs` and
- `src/Spaceflights/Catalogs/_01_Raw/Schemas/ShuttleSchema.cs` and

You can find these schemas online in the [Flowthru Spaceflights starter code](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/Spaceflights/src/Spaceflights/Catalogs/_01_Raw/Schemas).

## Create Catalog Items

We now have the **data** (the tables we downloaded earlier) and the **schemas** — what those tables actually look like.

With those two pieces of information, we can now create **Catalog** items for these tables! The purpose of the catalog is to bring together three pieces of information necessary to work with your data:

1. **How** the data is shaped — the *schema*
2. **What format** it's stored in (CSV, Parquet, Excel)
3. **Where** the data lives

For raw data, we'll put our catalog items into the file at:

```
Spaceflights
├── src/
    ├── Spaceflights/
        ├── Catalogs/              # Data catalog and schemas
            ├── _01_Raw/
                ├── Catalog.Raw.cs     # The Catalog for raw data
```

This is a new file. `Catalog` is a `partial` class, so each layer can declare its own catalog items in its own file, and they all end up on the same `Catalog`. The starter's `src/Spaceflights/Catalogs/Catalog.cs` already has a few CSV items, and we'll be creating three that look very similar. The pattern for catalog items is:

```csharp
using Flowthru.Data.Catalog;
using Spaceflights.Catalogs._01_Raw.Schemas;

namespace Spaceflights.Catalogs;

public partial class Catalog
{
  /// ...

  public IItem<IEnumerable<__SCHEMA__>> __NAME__ =>
    Declare(Item.Of<IEnumerable<__SCHEMA__>>("__NAME__")
      .CheckConformsToSchema()
      .Bind(b => b.__FORMAT__().OnLocal(LocalRoot.Data).At("__PATH__")));
  
  /// ...
}
```

`Item.Of` names the item and its type, `.Bind` says how and where it's stored, and `Declare` turns the finished declaration into the catalog item your Flows use.

`.CheckConformsToSchema()` is a **built-in check**. Flowthru runs built-in checks before any Step does (at *pre-flight*), so a file without the columns your schema expects stops the run with a clear message instead of failing halfway through. Every item already checks that its data exists ("should exist") without declaring it, so a missing file stops the run the same way; the other built-in checks are opt-in. For raw inputs like these, declare `.CheckConformsToSchema()` (its columns match the schema).

Let's break down what information we need, and where to put it:

1. In the `__NAME__` sections, we'll put the name of the catalog item, as we want to reference it in our code, later
2. In the `__SCHEMA__` sections, we'll use the name of the schema we created for the file
3. In the `__FORMAT__` section, we'll say how our data is stored — in this case, CSV
4. In the `__PATH__` section, we'll state where the data is located, relative to the `data/` folder. The item names that folder's root, `LocalRoot.Data`, and `Program.cs` binds the root to the folder with `BindRoot(…)`, so catalog paths start inside it.

For our CompanySchema then:

1. For the name, we'll simply name it Companies. Straightforward enough, right?
2. For the schema, we'll use our CompanySchema that we created earlier.
3. For the format, this data is stored as a CSV
4. And, for the path, the data is located at `data/01_Raw/companies.csv`, so its path under `LocalRoot.Data` is `01_Raw/companies.csv`.

Our entry for Companies, then, will look like:

<!-- flowthru:snippet:docs:catalog-raw-companies:start -->
```csharp
/// <summary>Raw company data imported from external sources.</summary>
public IItem<IEnumerable<CompanySchema>> Companies =>
  Declare(
    Item.Of<IEnumerable<CompanySchema>>("Companies")
      .CheckConformsToSchema()
      // About half of upstream ratings are blank; the preprocessing step drops those rows.
      .CheckEach(
        condition: c => c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
        label: "rating should be a percentage or blank"
      )
      .Check(
        condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
        label: "ids should be unique"
      )
      // Two of about 10,000 rows are blank, and preprocessing reads blank as false, so the
      // blanks are tolerated but bounded.
      .Check(
        condition: r =>
          r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
            .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
        label: "iata flag should almost always be present"
      )
      .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/companies.csv"))
  );
```
_(source: [`Spaceflights/Catalog.Raw.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/Spaceflights/src/Spaceflights/Catalogs/_01_Raw/Catalog.Raw.cs))_
<!-- flowthru:snippet:docs:catalog-raw-companies:end -->

There's more here than the pattern above. After `.CheckConformsToSchema()` come three **checks** of our own, which say what the data itself should look like:

- `.CheckEach` judges one row at a time. Here, a rating is either blank or a percentage. `Percent` is a regular expression, declared at the top of the file you'll see below.
- `.Check` on a table judges all of its rows together. Here, no two companies share an id, and no more than 0.1% of the rows have a blank IATA flag.

Each check has a `label`, a sentence that says what should be true. If one fails, the run stops and prints its label before any Step uses the bad data. Since every column in our raw files is text, this is how we find out that a price isn't a price before we try to do math with it.

The shuttles table is an Excel file, and the starter only includes the CSV format. Each format is its own package, so add Excel's to the project:

```bash
dotnet add src/Spaceflights package Flowthru.Extensions.Excel
```

We use the same pattern to add all three entries for our input tables. Note that the Excel item adds one extra call, `.WithSheet("Sheet1")`, to pick the worksheet:

<!-- flowthru:snippet:docs:catalog-raw-all:start -->
```csharp
using System.Text.RegularExpressions;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Spaceflights.Catalogs._01_Raw.Schemas;

namespace Spaceflights.Catalogs;

public partial class Catalog
{
  private static readonly Regex Percent = new(@"^\d{1,3}%$", RegexOptions.Compiled);
  private static readonly Regex Dollars = new(@"^\$[\d,]+(\.\d+)?$", RegexOptions.Compiled);

  /// <summary>Raw company data imported from external sources.</summary>
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("Companies")
        .CheckConformsToSchema()
        // About half of upstream ratings are blank; the preprocessing step drops those rows.
        .CheckEach(
          condition: c => c.CompanyRating.Length == 0 || Percent.IsMatch(c.CompanyRating),
          label: "rating should be a percentage or blank"
        )
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique"
        )
        // Two of about 10,000 rows are blank, and preprocessing reads blank as false, so the
        // blanks are tolerated but bounded.
        .Check(
          condition: r =>
            r.InvalidValues(c => c.IataApproved, validValues: ["t", "f"])
              .MustBeLessOrEqualTo(0.1, unit: CheckUnit.Percent),
          label: "iata flag should almost always be present"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/companies.csv"))
    );

  /// <summary>Raw review data imported from external sources.</summary>
  public IItem<IEnumerable<ReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("Reviews")
        .CheckConformsToSchema()
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .CheckEach(
          condition: r =>
            r.ReviewScoresRating.Length == 0 || decimal.TryParse(r.ReviewScoresRating, out _),
          label: "review score should be a number or blank"
        )
        // The join gives a shuttle one model input row per review.
        .Check(
          condition: r => r.DuplicateValues(review => review.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/reviews.csv"))
    );

  /// <summary>Raw shuttle data imported from external sources (Excel).</summary>
  public IItem<IEnumerable<ShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("Shuttles")
        .CheckConformsToSchema()
        .Check(
          condition: r => r.DuplicateValues(s => s.Id).MustBe(0),
          label: "ids should be unique"
        )
        .CheckEach(
          condition: s => Dollars.IsMatch(s.Price),
          label: "price should be a dollar amount"
        )
        // Preprocessing reads anything but "t" as incomplete.
        .CheckEach(
          condition: s =>
            (s.DCheckComplete is "t" or "f") && (s.MoonClearanceComplete is "t" or "f"),
          label: "completion flags should be t or f"
        )
        .Bind(b => b.Excel().WithSheet("Sheet1").OnLocal(LocalRoot.Data).At("01_Raw/shuttles.xlsx"))
    );
}
```
_(source: [`Spaceflights/Catalog.Raw.cs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/examples/starter/Spaceflights/src/Spaceflights/Catalogs/_01_Raw/Catalog.Raw.cs))_
<!-- flowthru:snippet:docs:catalog-raw-all:end -->


## What's Next?

Alright! We've got some Catalog entries: now what?

### Check your work!

At this point, your schemas and Catalog Entries should be correctly set up. You can confirm this by building the project:

```bash
dotnet build
```

If you have zero build issues: congratulations! We're ready to move onto our next step: defining the Steps that process this data.

You've defined schemas and registered raw datasets in the catalog. Next, you'll create a Flow that processes this data into a format ready for data science!

**Continue to: [Create a Flow](03-create-a-pipeline.md)**
