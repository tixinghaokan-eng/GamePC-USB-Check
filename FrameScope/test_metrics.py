import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from check import load, summary
from metrics import analyze, compare, gpu_report
from capture import command
from window import envelope


class Test(unittest.TestCase):
    def setUp(self):
        self.tmp = TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.path = Path(self.tmp.name)/"sample.csv"

    def sample(self,text,encoding="utf-8"):
        self.path.write_text(text,encoding=encoding)
        return self.path

    def test_math(self):
        r = analyze([10]*99+[100], 60)
        self.assertAlmostEqual(r["avg_fps"], 100000/1090, 2)
        self.assertEqual((r["low_1_fps"],r["p99_ms"],r["events"]),(10,10,1))

    def test_spans(self):
        r = analyze([16,60,70,20,90,16,16])
        self.assertEqual((r["events"],r["slow"],r["worst"][0]["peak_ms"]),(2,3,90))
        self.assertIsNone(r["low_1_fps"])

    def test_group_and_scrub(self):
        r, v = load(self.sample("Application,ProcessID,SwapChainAddress,MsBetweenPresents\nprivate.exe,1,x,10\nprivate.exe,1,x,11\nprivate.exe,1,y,120\napp,3,y,80\n"))
        self.assertEqual(v,[10,11])
        self.assertEqual(r["excluded"],2)
        self.assertNotIn("private",json.dumps(r)+summary({"A":r},{}))
        self.assertEqual(load(self.path,"APP")[1],[80])

    def test_csv(self):
        self.assertEqual(load(self.sample("FrameTime (ms);extra\n16,6;x\n0;x\ninf;x\nnan;x\n-1;x\n","utf-16"))[1],[16.6])
        self.assertEqual(load(self.sample("FrameTime\n10\n","utf-8-sig"))[1],[10])

    def test_bad(self):
        for t in ("","fps\n60","FrameTime\nNaN","FrameTime,FrameTime\n2,3","FrameTime\n-1"):
            with self.assertRaises(ValueError):
                load(self.sample(t))
        with self.assertRaises(ValueError):
            analyze([1],0)

    def test_sensor(self):
        r=gpu_report(self.sample("index, utilization.gpu [%], temperature.gpu, power.draw [W]\n0, 20, N/A, 12.4\n1, 98, 76, 70\n0, 80, 54, [N/A]\n"))
        self.assertEqual(r["0"]["load_pct"]["mean"],50)
        self.assertEqual(r["1"]["temp_c"]["max"],76)
        self.assertEqual(r["0"]["temp_c"]["n"],1)

    def test_graph_preserves_spike(self):
        self.assertEqual(max(envelope([10]*300+[310]+[16]*500,30)),310)

    def test_command(self):
        cmd=command("PresentMon-2.3.0-x64.exe","Game.exe",30,"demo.csv")
        self.assertNotIn("--stop_existing_session",cmd)
        for exe,game in (("other.exe","game.exe"),("PresentMon.exe","-arg.exe"),("PresentMon.exe","foo&bar.exe")):
            with self.assertRaises(ValueError):
                command(exe,game,30,"x")

    def test_comparison(self):
        self.assertIn("样本太短",compare(analyze([8]),analyze([10])))
        with self.assertRaises(ValueError):
            compare(analyze([8]),analyze([10],120))
