import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

from PIL import Image

spec = importlib.util.spec_from_file_location(
    "export_screenshots", Path(__file__).resolve().parents[2] / "scripts/export-screenshots.py")
exporter = importlib.util.module_from_spec(spec)
spec.loader.exec_module(exporter)


class ScreenshotExportTests(unittest.TestCase):
    def fixture(self, root, size=(2622, 1206), safe_errors=None):
        source = root / "raw"
        source.mkdir()
        names = ["01-city", "02-sana", "03-world-map", "04-trader"]
        (source / "manifest.json").write_text(json.dumps({"mode": "iphone"}))
        (source / "captures.json").write_text(json.dumps(names))
        (source / "resources.log").write_text("")
        (source / "safe-area-errors.json").write_text(json.dumps(safe_errors or []))
        image = Image.new("RGBA", size, (20, 30, 40, 255))
        for name in names:
            image.save(source / (name + ".png"))
        return source

    def test_iphone_exports_landscape_rgb_and_preserves_masters(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            source = self.fixture(root)
            output = root / "export"
            exporter.export(source, output)
            files = json.loads((output / "manifest.json").read_text())["files"]
            self.assertEqual(4, len(files))
            for name in files:
                with Image.open(output / name) as image:
                    self.assertEqual((2622, 1206), image.size)
                    self.assertEqual("RGB", image.mode)
                self.assertTrue((source / Path(name).with_suffix(".png")).exists())
            with self.assertRaises(ValueError):
                exporter.export(source, output)

    def test_iphone_rejects_portrait_or_diagnostic_dimensions(self):
        for size in [(1206, 2622), (2340, 1080), (2868, 1320)]:
            with self.subTest(size=size), tempfile.TemporaryDirectory() as folder:
                root = Path(folder)
                source = self.fixture(root, size=size)
                with self.assertRaises(ValueError):
                    exporter.export(source, root / "export")
                self.assertFalse((root / "export").exists())

    def test_safe_area_failure_prevents_export(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            source = self.fixture(root, size=(2, 2), safe_errors=["HUD outside screen"])
            with self.assertRaisesRegex(ValueError, "safe screen bounds"):
                exporter.export(source, root / "export")
            self.assertFalse((root / "export").exists())


if __name__ == "__main__":
    unittest.main()
