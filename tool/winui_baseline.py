"""Generate reproducible synthetic survey fixtures and summarize Windows benchmark samples.

Python 3.10+; standard library only. No production calls, app launches, or user-file reads
except explicit input. Generated datasets are synthetic test data, not survey control.
"""
from __future__ import annotations

import argparse
import csv
import hashlib
import json
import math
import statistics
from pathlib import Path

SCHEMA = 1
DEFAULT_SIZES = (1_000, 100_000, 1_000_000)
MAX_POINTS = 1_000_000
FIELDS = ("point_id", "easting", "northing", "elevation", "code")
SAMPLE_FIELDS = ("machine", "configuration", "build", "scenario", "cache", "dataset",
                 "metric", "unit", "run", "value")


def digest(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def millimetres(mm: int) -> str:
    return f"{mm // 1000}.{mm % 1000:03d}"


def row(index: int) -> list[str]:
    # A regular projected grid, with varying elevations. Integer mm avoid locale and
    # floating-point formatting differences. UTM 43N, synthetic near Pakistan.
    y, x = divmod(index, 1000)
    return [f"P{index + 1:07d}", millimetres(400_000_000 + x * 2_500),
            millimetres(3_700_000_000 + y * 2_500),
            millimetres(100_000 + ((x * 17 + y * 31) % 25_000)), "SYNTHETIC"]


def create_fixtures(directory: Path, sizes: tuple[int, ...] = DEFAULT_SIZES) -> dict:
    if not sizes or len(set(sizes)) != len(sizes) or any(
        type(n) is not int or not 1 <= n <= MAX_POINTS for n in sizes
    ):
        raise ValueError("sizes must be unique whole numbers between 1 and 1000000")
    # Fresh directory only: never overwrite a survey project or an existing test run.
    directory.mkdir(parents=True, exist_ok=False)
    manifest = {"schema": SCHEMA, "crs": "EPSG:32643", "horizontal_unit": "metre",
                "elevation_unit": "metre (synthetic, no real vertical datum)",
                "purpose": "synthetic benchmark only", "files": []}
    for size in sorted(sizes):
        path = directory / f"points-{size}.csv"
        with path.open("x", encoding="ascii", newline="") as out:
            writer = csv.writer(out, lineterminator="\n")
            writer.writerow(FIELDS)
            for index in range(size):
                writer.writerow(row(index))
        manifest["files"].append({"file": path.name, "rows": size,
                                  "size_bytes": path.stat().st_size, "sha256": digest(path),
                                  "first": row(0), "last": row(size - 1)})
    with (directory / "manifest.json").open("x", encoding="utf-8", newline="\n") as out:
        json.dump(manifest, out, indent=2, sort_keys=True)
        out.write("\n")
    return manifest


def verify_fixtures(directory: Path) -> int:
    manifest = json.loads((directory / "manifest.json").read_text(encoding="utf-8"))
    files = manifest.get("files")
    if manifest.get("schema") != SCHEMA or not isinstance(files, list) or not files:
        raise ValueError("invalid fixture manifest")
    seen = set()
    for item in files:
        n = item["rows"]
        if type(n) is not int or not 1 <= n <= MAX_POINTS or n in seen:
            raise ValueError("invalid or duplicate row count")
        seen.add(n)
        expected_name = f"points-{n}.csv"
        if item["file"] != expected_name:
            raise ValueError("invalid fixture filename")
        path = directory / expected_name
        if path.is_symlink() or path.stat().st_size != item["size_bytes"] or digest(path) != item["sha256"]:
            raise ValueError(f"size/hash mismatch: {expected_name}")
        with path.open(encoding="ascii", newline="") as source:
            reader = csv.reader(source)
            if tuple(next(reader, ())) != FIELDS:
                raise ValueError(f"invalid header: {expected_name}")
            count = 0
            for record in reader:
                if count >= n or record != row(count):
                    raise ValueError(f"row mismatch: {expected_name}, row {count + 1}")
                count += 1
            if count != n or item["first"] != row(0) or item["last"] != row(n - 1):
                raise ValueError(f"row count/manifest mismatch: {expected_name}")
    return len(files)


def summarize(samples: list[dict]) -> list[dict]:
    """Keep unlike workloads/builds separate; use nearest-rank p95, no false speedup."""
    if not isinstance(samples, list) or not samples:
        raise ValueError("samples must be a nonempty JSON array")
    groups: dict[tuple, dict[int, float]] = {}
    for sample in samples:
        if not isinstance(sample, dict) or set(sample) != set(SAMPLE_FIELDS):
            raise ValueError("each sample must contain exactly the documented fields")
        parts = tuple(sample[key] for key in SAMPLE_FIELDS[:-2])
        if any(not isinstance(part, str) or not part.strip() for part in parts):
            raise ValueError("sample metadata must be nonempty strings")
        run, value = sample["run"], sample["value"]
        if type(run) is not int or run < 1 or type(value) not in (int, float):
            raise ValueError("run must be positive and value numeric")
        if not math.isfinite(value) or value < 0:
            raise ValueError("negative/non-finite sample")
        if run in groups.setdefault(parts, {}):
            raise ValueError("duplicate run for identical benchmark group")
        groups[parts][run] = float(value)
    result = []
    for parts, runs in sorted(groups.items()):
        values = sorted(runs.values())
        result.append(dict(zip(SAMPLE_FIELDS[:-2], parts)) | {
            "n": len(values), "min": values[0], "median": statistics.median(values),
            "p95": values[math.ceil(0.95 * len(values)) - 1], "max": values[-1],
            "insufficient_for_p95": len(values) < 20,
        })
    return result


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    create = commands.add_parser("fixtures")
    create.add_argument("directory", type=Path)
    create.add_argument("--sizes", type=int, nargs="+", default=DEFAULT_SIZES)
    verify = commands.add_parser("verify")
    verify.add_argument("directory", type=Path)
    summary = commands.add_parser("summarize")
    summary.add_argument("samples", type=Path)
    args = parser.parse_args()
    try:
        if args.command == "fixtures":
            result = create_fixtures(args.directory, tuple(args.sizes))
        elif args.command == "verify":
            result = {"verified_files": verify_fixtures(args.directory)}
        else:
            result = summarize(json.loads(args.samples.read_text(encoding="utf-8")))
        print(json.dumps(result, indent=2, sort_keys=True, allow_nan=False))
    except (ValueError, OSError, KeyError, TypeError) as exc:
        parser.exit(2, f"Baseline error: {exc}\n")


if __name__ == "__main__":
    main()
