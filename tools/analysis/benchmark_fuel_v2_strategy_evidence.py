"""Add modeled pre-decision observations to the frozen Fuel V2 stress replay."""
import argparse
import json
import random
from pathlib import Path
from statistics import median


def read(path):
    with path.open() as stream:
        return {row["id"]: row for row in map(json.loads, stream)}


def add_evidence(observation, modeled_race):
    rng = random.Random("strategy-evidence-" + observation["id"])
    family = observation["family"]
    normal = median(observation["normalBurnSamples"])
    saving = median(observation["saveBurnSamples"])
    loss = median(observation["paceLossSamples"])
    enriched = observation.copy()
    # Eight paired trials with a shared track-condition effect and one flagged
    # traffic lap. The trials use the existing observed burn and pace centers.
    laps = []
    for index in range(9):
        common = rng.uniform(.977, 1.023)
        laps.append(dict(normalBurnLiters=normal * common * rng.uniform(.994, 1.006),
                         savingBurnLiters=saving * common * rng.uniform(.994, 1.006),
                         paceLossSeconds=max(0, loss + rng.uniform(-.12, .12) + (5 if index == 8 else 0)),
                         comparable=index != 8))
    # Keep intentionally sparse earlier evidence sparse. Benchmarks must never
    # turn one recorded fuel sample into eight apparent independent trials.
    if len(observation["normalBurnSamples"]) >= 5:
        enriched["matchedPaceLaps"] = laps

    if family == "changing-grip":
        enriched["conditionBurn"] = dict(fromDistanceLaps=0,
            recentNormalBurn=[normal * rng.uniform(1.015, 1.065) for _ in range(5)],
            recentSavingBurn=[saving * rng.uniform(1.025, 1.082) for _ in range(5)])

    if family == "mixed-service":
        enriched["matchedStops"] = [dict(
            pumpLitersPerSecond=rate, tireSeconds=tire, laneLossSeconds=lane,
            overlapFraction=overlap, underDeliveryLiters=0, otherServiceSeconds=other, comparable=True)
            for rate, tire, lane, overlap, other in zip(observation["pumpRateSamples"],
                observation["tireTimeSamples"], observation["pitLaneSamples"],
                (.0, .35, .65, 1.0), (0, 0, 6, 10), strict=True)]

    if family == "timed-classification":
        # The synthetic leader projection and pace estimate are noisy proxies
        # sampled independently of which strategy later wins. The model sees
        # them with their error bands. Hidden race outcomes are never inputs.
        # The archived truth file holds the latent schedule used to generate
        # those observations, separately from the modeled driving trajectories.
        seed_rng = random.Random(observation["seed"] * 13 + 71)
        seed_rng.uniform(-.22, .22)
        nominal_pace = seed_rng.uniform(76, 136)
        pace = nominal_pace * rng.uniform(.997, 1.003)
        flag = modeled_race["world"]["flag"] + rng.uniform(-.06, .06) * pace
        enriched["timedFinish"] = dict(firstCrossingDistance=1, earliestFlagSeconds=flag - .10 * pace,
            expectedFlagSeconds=flag, latestFlagSeconds=flag + .10 * pace,
            fastNormalLapSeconds=pace * .995, normalLapSeconds=pace, slowNormalLapSeconds=pace * 1.005)
    return enriched


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frozen", type=Path, help="Directory of frozen observations and modeled outcomes.")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    original = read(args.frozen / "service-observations.jsonl")
    modeled = read(args.frozen / "service-truth.jsonl")
    assert original.keys() == modeled.keys()
    with (args.output / "service-observations.jsonl").open("w") as output:
        for key, case in original.items():
            enriched = add_evidence(case, modeled[key])
            output.write(json.dumps(enriched, allow_nan=False) + "\n")


if __name__ == "__main__":
    main()
