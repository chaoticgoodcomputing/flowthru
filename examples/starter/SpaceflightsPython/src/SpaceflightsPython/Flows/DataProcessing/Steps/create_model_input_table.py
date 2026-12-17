"""Data joining step to create model input table."""
import logging

import polars as pl
from flowthru import step
from flowthru_schemas import frames

logger = logging.getLogger(__name__)


@step(
    inputs=["PreprocessedShuttleSchema", "PreprocessedCompanySchema", "ReviewSchema"],
    outputs=["ModelInputTableSchema"],
    cacheable=True,
)
def create_model_input_table(
    shuttles: frames.PreprocessedShuttleSchema,
    companies: frames.PreprocessedCompanySchema,
    reviews: frames.ReviewSchema,
) -> frames.ModelInputTableSchema:
    """Combines all data to create a model input table.

    Args:
        shuttles: Preprocessed data for shuttles.
        companies: Preprocessed data for companies.
        reviews: Raw data for reviews.
    Returns:
        Model input table.
    """
    ratings = reviews.select(
        pl.col("shuttle_id").cast(pl.Int32).alias("id"),
        pl.col("review_scores_rating").cast(pl.Float64, strict=False),
    )
    unrated = ratings["review_scores_rating"].null_count()
    if unrated > 0:
        logger.warning(
            "Dropped %d/%d reviews with unparseable rating scores", unrated, len(reviews)
        )

    # The company key is renamed so both sides share it: with left_on/right_on,
    # Pyrefly loses track of the joined table's columns. Joins don't promise a
    # row order, so the sort keeps the step's output the same on every run.
    joined = (
        shuttles.join(ratings, on="id")
        .join(companies.rename({"id": "company_id"}), on="company_id")
        .drop_nulls()
        .sort("id")
    )

    result = joined.select(
        pl.col("id").cast(pl.String).alias("shuttle_id"),
        "shuttle_type",
        "engine_type",
        pl.col("company_id").cast(pl.String),
        "engines",
        "passenger_capacity",
        "crew",
        "d_check_complete",
        "moon_clearance_complete",
        "price",
        "iata_approved",
        "company_rating",
        "company_location",
        "total_fleet_count",
        "review_scores_rating",
    )

    logger.info(
        "Joined %d shuttle rows × %d company rows × %d reviews → %d model-input rows",
        len(shuttles), len(companies), len(reviews), len(result),
    )
    return result
