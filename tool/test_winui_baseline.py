import json
import tempfile
import unittest
from pathlib import Path

from winui_baseline import create_fixtures, verify_fixtures, summarize, row


class FixtureTests(unittest.TestCase):
    def test_deterministic_and_verifiable(self):
        with tempfile.TemporaryDirectory() as temp:
            a, b = (Path(temp) / name for name in ("a", "b"))
            self.assertEqual(create_fixtures(a, (3, 1001)), create_fixtures(b, (1001, 3)))
            self.assertEqual(verify_fixtures(a), 2)
            self.assertEqual((a / "points-3.csv").read_bytes(), (b / "points-3.csv").read_bytes())

    def test_grid_coordinate(self):
        self.assertEqual(row(0), ["P0000001", "400000.000", "3700000.000", "100.000", "SYNTHETIC"])
        self.assertEqual(row(1000)[1:3], ["400000.000", "3700002.500"])

    def test_never_overwrites_directory(self):
        with tempfile.TemporaryDirectory() as temp:
            with self.assertRaises(FileExistsError):
                create_fixtures(Path(temp), (1,))

    def test_tampering_rejected(self):
        with tempfile.TemporaryDirectory() as temp:
            directory = Path(temp) / "data"
            create_fixtures(directory, (2,))
            with (directory / "points-2.csv").open("ab") as out:
                out.write(b"bad")
            with self.assertRaisesRegex(ValueError, "size/hash"):
                verify_fixtures(directory)

    def test_manifest_path_traversal_rejected(self):
        with tempfile.TemporaryDirectory() as temp:
            directory = Path(temp) / "data"
            manifest = create_fixtures(directory, (2,))
            manifest["files"][0]["file"] = "../outside.csv"
            (directory / "manifest.json").write_text(json.dumps(manifest), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "filename"):
                verify_fixtures(directory)

    def test_invalid_sizes(self):
        with tempfile.TemporaryDirectory() as temp:
            for sizes in ((), (0,), (-1,), (1_000_001,), (2, 2), (True,)):
                with self.assertRaises(ValueError):
                    create_fixtures(Path(temp) / "data", sizes)


def sample(run=1, value=100, **changes):
    return dict(machine="reference-01", configuration="release-offline", build="flutter-reference",
                scenario="cold-home", cache="cold", dataset="none", metric="tti", unit="ms",
                run=run, value=value) | changes


class SampleTests(unittest.TestCase):
    def test_summary_statistics(self):
        result = summarize([sample(i, i * 10) for i in range(1, 21)])[0]
        self.assertEqual((result["n"], result["median"], result["p95"]), (20, 105, 190))
        self.assertFalse(result["insufficient_for_p95"])

    def test_groups_not_combined(self):
        result = summarize([sample(), sample(build="winui"), sample(cache="warm"),
                            sample(unit="s"), sample(configuration="another"), sample(dataset="points")])
        self.assertEqual(len(result), 6)
        self.assertTrue(all(group["insufficient_for_p95"] for group in result))

    def test_duplicate_rejected(self):
        with self.assertRaisesRegex(ValueError, "duplicate"):
            summarize([sample(), sample(value=50)])

    def test_invalid_samples(self):
        for s in (sample(value=float("nan")), sample(value=float("inf")), sample(value=-1),
                  sample(run=0), sample(run=True), sample(value=True), sample(machine=""), {}):
            with self.assertRaises(ValueError):
                summarize([s])
        with self.assertRaises(ValueError):
            summarize([])


if __name__ == "__main__":
    unittest.main()
