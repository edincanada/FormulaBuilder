# Copyright 2026 Ed Arvelaez
#
# Licensed under the Apache License, Version 2.0 (the "License");
# you may not use this file except in compliance with the License.
# You may obtain a copy of the License at
#
#     http://www.apache.org/licenses/LICENSE-2.0
#
# Unless required by applicable law or agreed to in writing, software
# distributed under the License is distributed on an "AS IS" BASIS,
# WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
# See the License for the specific language governing permissions and
# limitations under the License.

"""Validate complete Java/Python stdout against independent mathematical references."""

import argparse
import csv
import json
import math
from fractions import Fraction
from pathlib import Path

FORMATS = ("json", "xml", "yaml")
CASE_IDS = frozenset((
    "quadratic_positive", "quadratic_negative", "root_positive", "root_negative",
    "det_dense", "det_singular", "det_identity", "det_swap", "newton_two", "newton_nine",
    "taylor_positive", "taylor_negative", "gaussian_center", "gaussian_offset", "compound", "cosine_side",
))


def determinant(parameters):
    # Exact rational Gaussian elimination, independent of the fixture's cofactor expansion.
    rows = [[Fraction(parameters[f"m{r}{c}"]) for c in range(1, 5)] for r in range(1, 5)]
    result = Fraction(1)
    for col in range(4):
        pivot = next((r for r in range(col, 4) if rows[r][col]), None)
        if pivot is None:
            return 0.0
        if pivot != col:
            rows[col], rows[pivot] = rows[pivot], rows[col]
            result = -result
        diagonal = rows[col][col]
        result *= diagonal
        for row in range(col + 1, 4):
            factor = rows[row][col] / diagonal
            for other in range(col + 1, 4):
                rows[row][other] -= factor * rows[col][other]
    return float(result)


def reference(case):
    p = dict(assignment.split("=") for assignment in case["parameters"].split(";"))
    values = {name: float(value) for name, value in p.items()}
    formula = (case["namespace"], case["formula"])
    if formula == ("algebra", "quadratic"):
        return values["a"] * values["x"] ** 2 + values["b"] * values["x"] + values["c"], 1e-12
    if formula in (("roots", "positive"), ("roots", "negative")):
        a, b, c = (values[name] for name in ("a", "b", "c"))
        sign = 1 if formula[1] == "positive" else -1
        return (-b + sign * math.sqrt(b * b - 4 * a * c)) / (2 * a), 1e-12
    if formula == ("linear", "det4"):
        return determinant(p), 1e-12
    if formula == ("approximation", "newton_sqrt"):
        # Cases must reach the actual root; no copied Newton iteration in this oracle.
        return math.sqrt(values["s"]), 1e-12
    if formula == ("approximation", "sin_taylor"):
        # Compare the polynomial to sine itself, allowing its degree-seven truncation error at |x|=.5.
        return math.sin(values["x"]), 6e-9
    if formula == ("statistics", "gaussian"):
        z = (values["x"] - values["mu"]) / values["sigma"]
        return math.exp(-z * z / 2) / (values["sigma"] * math.sqrt(2 * math.pi)), 1e-12
    if formula == ("finance", "compound"):
        # exp/log1p is an independent numerical path from the fixture's power expression.
        exponent = values["n"] * values["years"] * math.log1p(values["rate"] / values["n"])
        return values["principal"] * math.exp(exponent), 1e-10
    if formula == ("geometry", "cosine_side"):
        # Distance between two Cartesian points, rather than the fixture's law-of-cosines expression.
        return math.hypot(values["a"] - values["b"] * math.cos(values["theta"]),
                          values["b"] * math.sin(values["theta"])), 1e-12
    raise ValueError(f"Unknown formula: {formula}")


def read_cases(directory):
    with (directory / "cases.tsv").open(encoding="utf-8", newline="") as stream:
        cases = list(csv.DictReader(stream, delimiter="\t"))
    if len(cases) != len(CASE_IDS) or {case["id"] for case in cases} != CASE_IDS:
        raise ValueError("Case manifest must contain all 16 distinct smoke cases")
    return {case["id"]: case for case in cases}


def unique_object(pairs):
    result = {}
    for name, value in pairs:
        if name in result:
            raise ValueError(f"Duplicate JSON field: {name}")
        result[name] = value
    return result


def validate(lines, cases, language, repetitions):
    if repetitions < 1:
        raise ValueError("Repetitions must be positive")
    seen = set()
    references = {name: reference(case) for name, case in cases.items()}
    for line_number, line in enumerate(lines, 1):
        record = json.loads(line, object_pairs_hook=unique_object)
        if not isinstance(record, dict) or set(record) != {"language", "format", "case", "sample", "iterations", "result"}:
            raise ValueError(f"Invalid record schema at line {line_number}")
        if record["language"] != language or record["format"] not in FORMATS or record["case"] not in cases:
            raise ValueError(f"Unexpected result identity at line {line_number}")
        sample = record["sample"]
        if type(sample) is not int or not 0 <= sample < repetitions:
            raise ValueError(f"Invalid sample at line {line_number}")
        case = cases[record["case"]]
        if type(record["iterations"]) is not int or record["iterations"] != int(case["iterations"]):
            raise ValueError(f"Incorrect iteration count at line {line_number}")
        key = (record["format"], record["case"], sample)
        if key in seen:
            raise ValueError(f"Duplicate result: {key}")
        seen.add(key)
        value = record["result"]
        expected, absolute = references[record["case"]]
        if type(value) not in (int, float) or not math.isfinite(value):
            raise ValueError(f"Nonfinite or nonnumeric result: {key}")
        if not math.isclose(value, expected, rel_tol=1e-12, abs_tol=absolute):
            raise ValueError(f"Incorrect result {key}: got {value}, expected {expected}")
    required = {(format_name, name, sample) for format_name in FORMATS
                for name in cases for sample in range(repetitions)}
    if seen != required:
        raise ValueError(f"Incomplete output: received {len(seen)} of {len(required)} results; missing {sorted(required - seen)[:5]}")
    return len(seen)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--language", required=True, choices=("java", "python"))
    parser.add_argument("--smoke-directory", type=Path, required=True)
    parser.add_argument("--repetitions", type=int, default=8)
    args = parser.parse_args()
    with args.output.open(encoding="utf-8-sig") as lines:
        count = validate(lines, read_cases(args.smoke_directory), args.language, args.repetitions)
    print(f"Validated {count} {args.language} results across JSON, XML and YAML.")


if __name__ == "__main__":
    main()
