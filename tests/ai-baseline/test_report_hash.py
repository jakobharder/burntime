"""Ensure timing noise cannot hide or invent AI behavior changes."""
from pathlib import Path
import subprocess
import tempfile
import unittest


SCRIPT = Path(__file__).resolve().parents[2] / "scripts/ai-refactor-check.sh"
BEHAVIOR = """Burntime headless simulation
Completed turns: 100
Players
- P1: health 100, food 20, water 20
Timeline
Turn 1: P1 captured Sana.

Repeated attack plans (review only; restarts can be legitimate)
P1: target Sana, 3 starts.
"""


class ReportHashTests(unittest.TestCase):
    def report_hash(self, text):
        with tempfile.TemporaryDirectory() as folder:
            report = Path(folder) / "report.txt"
            report.write_text(text)
            return subprocess.check_output(
                ["bash", "-c", 'source "$1"; report_hash "$2"',
                 "report-hash-test", str(SCRIPT), str(report)], text=True).strip()

    def test_timing_values_and_threshold_crossings_do_not_change_hash(self):
        fast = """Turn processing performance
- Slow turns (>=1000 ms): 0/100
- Longest turn: 1 at 80 ms (AI 60 ms, world 20 ms)

"""
        slow = """Turn processing performance
- Slow turns (>=1000 ms): 1/100
- Longest turn: 1 at 2000 ms (AI 1800 ms, world 200 ms)
- Turn 1: 2000 ms (AI 1800 ms, world 200 ms)

"""
        diagnostics = """Turn 1: P1 FindBestTradeCity took 20 ms.
Turn 1: P1 slow AI turn 2000 ms: local opportunities 500 ms.
Turn 1: P1 slow decision planning 600 ms: context 100 ms.
Turn 1: P1 Trading.AddCandidates took 100 ms: delivery 50 ms.
"""
        expected = self.report_hash(BEHAVIOR)
        self.assertEqual(expected, self.report_hash(fast + BEHAVIOR))
        self.assertEqual(expected, self.report_hash(slow + BEHAVIOR + diagnostics))

    def test_gameplay_changes_still_change_hash(self):
        expected = self.report_hash(BEHAVIOR)
        for before, after in [("health 100", "health 75"),
                              ("captured Sana", "left Sana"),
                              ("3 starts", "4 starts")]:
            with self.subTest(change=after):
                self.assertNotEqual(expected, self.report_hash(BEHAVIOR.replace(before, after)))


if __name__ == "__main__":
    unittest.main()
