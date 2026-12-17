"""Model evaluation step."""
import logging

import numpy as np
from flowthru import step
from flowthru_schemas import frames, records
from sklearn.metrics import max_error, mean_absolute_error, r2_score

logger = logging.getLogger(__name__)


@step()
def evaluate_model(
    regressor_params: records.LinearRegressionModel,
    X_test: frames.XValues,
    y_test: frames.YValues,
) -> records.ModelMetrics:
    """Calculates and logs the coefficient of determination.

    Args:
        regressor_params: Dictionary with model parameters (Coefficients, Intercept, FeatureNames).
        X_test: Testing data of independent features.
        y_test: Testing data for price (single column).

    Returns:
        Dictionary with metrics (r2_score, mae, max_error).
    """
    # Reconstruct predictions from model parameters: y = X @ coef + intercept
    coefficients = np.array(regressor_params['Coefficients'])
    intercept = regressor_params['Intercept']

    # Put the columns in the order the model was trained on
    features = X_test.select(regressor_params['FeatureNames']).to_numpy()
    y_pred = features @ coefficients + intercept

    score = r2_score(y_test["price"], y_pred)
    mae = mean_absolute_error(y_test["price"], y_pred)
    me = max_error(y_test["price"], y_pred)

    logger.info(
        "Evaluated on %d test rows: R²=%.3f, MAE=%.2f, MaxError=%.2f",
        len(y_test), score, mae, me,
    )

    return {
        "R2Score": float(score),
        "MeanAbsoluteError": float(mae),
        "MaxError": float(me),
    }
