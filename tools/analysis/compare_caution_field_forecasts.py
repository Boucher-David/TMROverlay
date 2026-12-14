"""Measure whether same-group pit entries help predict a car's next entry."""

import argparse
import json
from collections import defaultdict
from pathlib import Path
from random import Random
from statistics import mean

from tools.analysis.benchmark_competitor_strategy import HORIZONS, next_entry_outcome, observed_stint_age, pairs
from tools.analysis.competitor_fuel_evidence import fuel_hypotheses


def field_features(observed):
    context = observed["raceContext"]
    fuel = fuel_hypotheses(observed["input"])
    own = [context["eligibleAfterSeconds"], context["restartAfterSeconds"], context["groupRank"],
           context["eligiblePeers"], observed_stint_age(observed), fuel.center if fuel else None]
    return own, context["eligiblePeerEntries"] / context["eligiblePeers"]


def field_checkpoints(directory):
    for observed, truth in pairs(directory):
        if truth["scenario"] != "caution-field":
            continue
        # Examine a driver's first decision while still outside pit road.
        if observed["raceContext"]["onPitRoad"] or len(observed["input"]["pitVisits"]) > 1:
            continue
        own, peers = field_features(observed)
        outcomes = [next_entry_outcome(observed["sessionSeconds"], horizon, truth) for horizon in HORIZONS]
        yield observed["input"]["raceId"], own, peers, outcomes


def paired_race_interval(by_race):
    totals = list(by_race.values())
    rng = Random(827)
    draws = []
    for _ in range(2000):
        counts, differences = zip(*rng.choices(totals, k=len(totals)))
        draws.append(sum(differences) / sum(counts))
    draws.sort()
    return [draws[50], draws[1950]]


def compare_fields(training, holdout):
    import numpy as np
    from sklearn.ensemble import HistGradientBoostingClassifier

    training = list(field_checkpoints(training))
    holdout = list(field_checkpoints(holdout))
    training_races = {row[0] for row in training}
    holdout_races = {row[0] for row in holdout}
    if not training_races or not holdout_races or training_races & holdout_races:
        raise ValueError("Use distinct training and holdout fields")

    train_features = np.asarray([own + [peers] for _, own, peers, _ in training], dtype=float)
    test_features = np.asarray([own + [peers] for _, own, peers, _ in holdout], dtype=float)
    report = dict(trainingRaces=len(training_races), holdoutRaces=len(holdout_races), nextPitEntry={})
    for index, horizon in enumerate(HORIZONS):
        train_labels = np.asarray([row[-1][index] for row in training], dtype=float)
        test_labels = np.asarray([row[-1][index] for row in holdout], dtype=float)
        known_training = np.isfinite(train_labels)
        known_holdout = np.isfinite(test_labels)
        predictions = []
        for features in (slice(None, -1), slice(None)):
            model = HistGradientBoostingClassifier(max_iter=100, max_leaf_nodes=12, min_samples_leaf=35,
                                                   random_state=71, early_stopping=False)
            model.fit(train_features[known_training, features], train_labels[known_training])
            predictions.append(model.predict_proba(test_features[known_holdout, features])[:, 1])
        labels = test_labels[known_holdout]
        baseline_errors, field_errors = [(prediction - labels) ** 2 for prediction in predictions]
        scored_races = [row[0] for row, known in zip(holdout, known_holdout, strict=True) if known]
        by_race = defaultdict(lambda: [0, 0.0])
        for race, difference in zip(scored_races, field_errors - baseline_errors, strict=True):
            by_race[race][0] += 1
            by_race[race][1] += float(difference)
        report["nextPitEntry"][str(horizon)] = dict(scored=len(labels), observedRate=mean(labels),
                                                   ownAndRaceControlBrier=mean(baseline_errors),
                                                   withPeerEntriesBrier=mean(field_errors),
                                                   pairedBrierDifference95=paired_race_interval(by_race))
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("training", type=Path)
    parser.add_argument("holdout", type=Path)
    args = parser.parse_args()
    print(json.dumps(compare_fields(args.training, args.holdout), indent=2, allow_nan=False))
