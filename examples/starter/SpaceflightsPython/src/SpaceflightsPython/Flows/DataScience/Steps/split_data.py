"""Data splitting step for train/test split.

``options`` is a single C# record rather than a table, so it arrives as a
dict whose keys are the record's property names (PascalCase).
"""
import logging

from flowthru import step
from flowthru_schemas import frames, records
from sklearn.model_selection import train_test_split

logger = logging.getLogger(__name__)


@step(cacheable=True)
def split_data(
    data: frames.ModelInputTableSchema, options: records.SplitDataOptions
) -> tuple[frames.XValues, frames.XValues, frames.YValues, frames.YValues]:
    """Splits data into features and targets training and test sets.

    Args:
        data: Data containing features and target.
        options: SplitDataOptions singleton — TestSize, RandomState, Features.
    Returns:
        Tuple of (X_train, X_test, y_train, y_test) as DataFrames.
    """
    test_size = options["TestSize"]
    random_state = options["RandomState"]

    X = data.select(options["Features"])
    y = data.select("price")
    # scikit-learn's results are untyped, and the feature columns come from configuration,
    # so Flowthru checks these tables against XValues and YValues when the step returns.
    X_train, X_test, y_train, y_test = train_test_split(
        X, y, test_size=test_size, random_state=random_state
    )

    logger.info(
        "Split %d rows: %d train / %d test (%.0f%% test, seed=%d)",
        len(data), len(X_train), len(X_test), test_size * 100, random_state,
    )

    return X_train, X_test, y_train, y_test
