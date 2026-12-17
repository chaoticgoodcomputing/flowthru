"""Data preprocessing steps for companies data."""
import logging

import polars as pl
from flowthru import step
from flowthru_schemas import frames

logger = logging.getLogger(__name__)


# region docs:step-python-def
@step(cacheable=True)
def preprocess_companies(companies: frames.CompanySchema) -> frames.PreprocessedCompanySchema:
    # endregion
    """Preprocesses the data for companies.

    Args:
        companies: Raw data.
    Returns:
        Preprocessed data, with `company_rating` converted to a float and
        `iata_approved` converted to boolean.
    """
    # An empty cell is a missing value. Any other text that isn't a number fails the cast.
    # Naming each column (company_rating=...) lets the type checker follow it through text functions.
    cleaned = companies.with_columns(
        company_rating=pl.col("company_rating").str.replace("%", "").replace("", None),
        total_fleet_count=pl.col("total_fleet_count").replace("", None),
    )
    parsed = cleaned.select(
        pl.col("id").cast(pl.Int32),
        pl.col("company_rating").cast(pl.Float64) / 100,
        pl.col("iata_approved") == "t",
        "company_location",
        pl.col("total_fleet_count").cast(pl.Float64),
    )
    result = parsed.drop_nulls("company_rating")

    dropped = len(companies) - len(result)
    if dropped > 0:
        logger.warning(
            "Dropped %d/%d company rows with invalid rating percentages",
            dropped, len(companies),
        )
    else:
        logger.info("Preprocessed %d company rows", len(result))

    return result
