"""Model prediction generation step."""
import logging

import numpy as np
import polars as pl
from flowthru import step
from flowthru_schemas import frames, records

logger = logging.getLogger(__name__)


@step()
def generate_predictions(
    regressor_params: records.LinearRegressionModel,
    X_test: frames.XValues,
    y_test: frames.YValues,
) -> frames.ModelPredictions:
    """Generate predictions from the trained model for visualization.
    
    Args:
        regressor_params: Dictionary with model parameters (Coefficients, Intercept, FeatureNames).
        X_test: Testing data of independent features.
        y_test: Testing data for price (single column).
        
    Returns:
        DataFrame with Actual and Predicted columns.
    """
    logger.info(f"[generate_predictions] Starting with X_test {X_test.shape}, y_test {y_test.shape}")
    logger.info(f"[generate_predictions] Model has {len(regressor_params['Coefficients'])} coefficients")
    
    # Reconstruct predictions from model parameters: y = X @ coef + intercept
    logger.info("[generate_predictions] Making predictions using model parameters")
    coefficients = np.array(regressor_params['Coefficients'])
    intercept = regressor_params['Intercept']
    
    # Put the columns in the order the model was trained on
    features = X_test.select(regressor_params['FeatureNames']).to_numpy()
    y_pred = features @ coefficients + intercept
    
    logger.info(f"[generate_predictions] Generated {len(y_pred)} predictions")
    
    # Create DataFrame with actual and predicted values
    result = y_test.select(
        pl.col("price").alias("Actual"),
        pl.lit(pl.Series(y_pred), dtype=pl.Float64).alias("Predicted"),
    )
    
    logger.info(f"[generate_predictions] Returning {len(result)} prediction records")
    return result
