"""Fit pit-entry risks and fuel intervals on labeled spectator training races."""

import argparse
import gzip
import json
from pathlib import Path

from tools.analysis.benchmark_competitor_strategy import HORIZONS, blind_id, managed_forecasts
from tools.analysis.competitor_fuel_evidence import fuel_hypotheses, race_features


def archive(path, managed, training):
    with gzip.open(path, "rt", encoding="utf-8") as source:
        for row in map(json.loads, source):
            evidence = row["input"]
            fuel = fuel_hypotheses(evidence)
            base, extra = race_features(row, managed[row["id"]], fuel)
            # Training labels are read from the public training package. Holdout
            # prediction does not read the reference scorer's ground truth.
            labels = row["labels"] if training else None
            yield row["id"], evidence["raceId"], evidence["effectiveCapacityLiters"], base, extra, fuel, labels


def reconcile_horizons(probabilities):
    near, later = probabilities
    if near > later:
        return [(near + later) / 2] * 2
    return [near, later]


def fitted_predictions(training, holdout, without_visits):
    import numpy as np
    from sklearn.ensemble import HistGradientBoostingClassifier, HistGradientBoostingRegressor
    from sklearn.isotonic import IsotonicRegression
    from sklearn.model_selection import GroupKFold

    train = np.asarray([base + ([] if without_visits else extra) for _, _, _, base, extra, _, _ in training])
    test = np.asarray([base + ([] if without_visits else extra) for _, _, _, base, extra, _, _ in holdout])
    labels = np.asarray([[row[-1][f"pit{horizon}"] for horizon in HORIZONS] for row in training], dtype=float)
    race_groups = [row[1] for row in training]
    folds = list(GroupKFold(n_splits=4, shuffle=True, random_state=51).split(train, groups=race_groups))
    output = np.empty((len(holdout), len(HORIZONS)))
    settings = dict(learning_rate=.075, max_iter=190, max_leaf_nodes=27, min_samples_leaf=45,
                    l2_regularization=2, early_stopping=False, random_state=51)
    for index in range(len(HORIZONS)):
        target = labels[:, index]
        scored = np.isfinite(target)
        out_of_fold = np.empty(len(training))
        for fit, validate in folds:
            known = fit[scored[fit]]
            model = HistGradientBoostingClassifier(**settings).fit(train[known], target[known])
            out_of_fold[validate] = model.predict_proba(train[validate])[:, 1]
        calibration = IsotonicRegression(out_of_bounds="clip").fit(out_of_fold[scored], target[scored])
        model = HistGradientBoostingClassifier(**settings).fit(train[scored], target[scored])
        output[:, index] = calibration.predict(model.predict_proba(test)[:, 1])

    if without_visits:
        return output, {}

    def fuel_training(row):
        _, _, capacity, _, _, fuel, labels = row
        return (labels["fuelLiters"] - fuel.center) / capacity if fuel else np.nan

    residual = np.asarray([fuel_training(row) for row in training])
    supported = np.isfinite(residual)
    test_supported = np.asarray([row[-2] is not None for row in holdout])
    test_indices = np.flatnonzero(test_supported)
    seen_service = np.asarray([bool(row[-2] and row[-2].after_service) for row in training])
    validation_limits = np.full((len(training), 2), np.nan)
    output_limits = np.empty((len(test_indices), 2))
    for index, quantile in enumerate((.05, .95)):
        for fit, validate in folds:
            known = fit[supported[fit]]
            model = HistGradientBoostingRegressor(loss="quantile", quantile=quantile, **settings)
            model.fit(train[known], residual[known])
            validation_limits[validate, index] = model.predict(train[validate])
        model = HistGradientBoostingRegressor(loss="quantile", quantile=quantile, **settings)
        model.fit(train[supported], residual[supported])
        output_limits[:, index] = model.predict(test[test_indices])

    validation_limits.sort(axis=1)
    deficits = np.maximum(validation_limits[:, 0] - residual, residual - validation_limits[:, 1])
    expansions = {}
    for group in (False, True):
        selected = deficits[supported & (seen_service == group)]
        if len(selected) < 100:
            selected = deficits[supported]
        # Expand one interval per checkpoint using errors from whole held-out training races.
        expansions[group] = max(0, float(np.quantile(selected, .90, method="higher")))

    intervals = {}
    for index, (lower, upper) in zip(test_indices, output_limits):
        key, _, capacity, _, _, fuel, _ = holdout[index]
        expansion = expansions[fuel.after_service]
        lower, upper = sorted((lower, upper))
        intervals[key] = dict(lowerLiters=clip_fuel(fuel.center + capacity * (lower - expansion), capacity),
                              upperLiters=clip_fuel(fuel.center + capacity * (upper + expansion), capacity))
    return output, intervals


def clip_fuel(value, capacity):
    return min(capacity, max(0.0, float(value)))


def forecast(directory, destination, without_visits=False, training_directory=None):
    managed = {blind_id(key): value for key, value in managed_forecasts(directory, required=True).items()}
    train_root = training_directory or directory
    train_managed = (managed if train_root == directory else
                     {blind_id(key): value for key, value in managed_forecasts(train_root, required=True).items()})
    labeled = list(archive(train_root / "blind" / "training.jsonl.gz", train_managed, training=True))
    holdout = list(archive(directory / "blind" / "holdout.jsonl.gz", managed, training=False))
    if {row[1] for row in labeled} & {row[1] for row in holdout}:
        raise ValueError("The training and scoring races overlap")
    risks, intervals = fitted_predictions(labeled, holdout, without_visits)
    with gzip.open(destination, "wt", encoding="utf-8") as result:
        for row, estimates in zip(holdout, risks, strict=True):
            key = row[0]
            probabilities = dict(zip(map(str, HORIZONS), reconcile_horizons(estimates), strict=True))
            print(json.dumps(dict(id=key, nextPitEntry=probabilities, conditionalFuel=intervals.get(key)),
                             allow_nan=False), file=result)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("destination", type=Path)
    parser.add_argument("--training-directory", type=Path, help="Use previously generated training races")
    parser.add_argument("--without-visits", action="store_true",
                        help="Ablate the extra visible stop and fuel features and omit fuel intervals")
    args = parser.parse_args()
    forecast(args.directory, args.destination, args.without_visits, args.training_directory)
