"""Model training step using scikit-learn."""
import logging

from flowthru import step
from flowthru_schemas import frames, records
from sklearn.linear_model import LinearRegression

logger = logging.getLogger(__name__)


@step()
def train_model(
    X_train: frames.XValues, y_train: frames.YValues
) -> records.LinearRegressionModel:
    """Trains the linear regression model.

    Args:
        X_train: Training data of independent features.
        y_train: Training data for price (single column).

    Returns:
        Dictionary with model parameters (coefficients, intercept, feature_names).
    """
    logger.info(
        "Training linear regression on %d samples × %d features",
        len(X_train), X_train.shape[1],
    )

    regressor = LinearRegression()
    regressor.fit(X_train, y_train["price"])

    result: records.LinearRegressionModel = {
        "Coefficients": regressor.coef_.tolist(),
        "Intercept": float(regressor.intercept_),
        "FeatureNames": X_train.columns,
    }
    logger.info(
        "Training complete (intercept=%.2f, %d coefficients)",
        result["Intercept"], len(result["Coefficients"]),
    )
    return result
