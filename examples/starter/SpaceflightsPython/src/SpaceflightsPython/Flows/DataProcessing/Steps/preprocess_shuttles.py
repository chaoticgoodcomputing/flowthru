"""Data preprocessing steps for shuttle data."""
import logging

import polars as pl
from flowthru import step
from flowthru_schemas import frames

logger = logging.getLogger(__name__)


@step(cacheable=True)
def preprocess_shuttles(shuttles: frames.ShuttleSchema) -> frames.PreprocessedShuttleSchema:
    """Preprocesses the data for shuttles.

    Args:
        shuttles: Raw data.
    Returns:
        Preprocessed data, with `price` converted to a float and `d_check_complete`,
        `moon_clearance_complete` converted to boolean.
    """
    # An empty cell is a missing value. Any other text that isn't a number fails the cast.
    # Naming each column (id=...) lets the type checker follow it through text functions.
    cleaned = shuttles.with_columns(
        id=pl.col("id").replace("", None),
        company_id=pl.col("company_id").replace("", None),
        engines=pl.col("engines").replace("", None),
        passenger_capacity=pl.col("passenger_capacity").replace("", None),
        crew=pl.col("crew").replace("", None),
        price=pl.col("price").str.replace_all(r"[$,]", "").replace("", None),
    )
    parsed = cleaned.select(
        pl.col("id").cast(pl.Int32),
        "shuttle_type",
        "engine_type",
        pl.col("company_id").cast(pl.Int32),
        pl.col("engines").cast(pl.Int32),
        pl.col("passenger_capacity").cast(pl.Int32),
        pl.col("crew").cast(pl.Int32),
        pl.col("price").cast(pl.Float64),
        pl.col("d_check_complete") == "t",
        pl.col("moon_clearance_complete") == "t",
    )
    result = parsed.drop_nulls(
        ["id", "company_id", "engines", "passenger_capacity", "crew", "price"]
    )

    dropped = len(shuttles) - len(result)
    if dropped > 0:
        logger.warning(
            "Dropped %d/%d shuttle rows with invalid numeric/currency fields",
            dropped, len(shuttles),
        )
    else:
        logger.info("Preprocessed %d shuttle rows", len(result))

    return result
