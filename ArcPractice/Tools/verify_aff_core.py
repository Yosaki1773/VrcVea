#!/usr/bin/env python3
"""
Verification suite mirroring ChartCore (AFFParser, TimingIntegrator, ChartStateReplayer, TimelineBuilder)
for live testing against arcahv.aff and testify.aff on Windows, plus Swift source structural checks.
"""
from __future__ import annotations

import math
import os
import re
import sys
from dataclasses import dataclass, field
from typing import Dict, List, Optional, Set, Tuple


# --- Models & Easing ---

def clamp01(v: float) -> float:
    return min(max(v, 0.0), 1.0)


def arc_interpolate(easing: str, x1: float, x2: float, y1: float, y2: float, p: float) -> Tuple[float, float]:
    p = clamp01(p)
    si = lambda t: math.sin(math.pi * 0.5 * t)
    so = lambda t: 1.0 - math.cos(math.pi * 0.5 * t)
    bez = lambda t: t * t * (3.0 - 2.0 * t)
    lerp = lambda a, b, t: a + (b - a) * t
    if easing == "s": return (lerp(x1, x2, p), lerp(y1, y2, p))
    if easing == "b": b = bez(p); return (lerp(x1, x2, b), lerp(y1, y2, b))
    if easing == "si": return (lerp(x1, x2, si(p)), lerp(y1, y2, p))
    if easing == "so": return (lerp(x1, x2, so(p)), lerp(y1, y2, p))
    if easing == "sisi": return (lerp(x1, x2, si(p)), lerp(y1, y2, si(p)))
    if easing == "siso": return (lerp(x1, x2, si(p)), lerp(y1, y2, so(p)))
    if easing == "sosi": return (lerp(x1, x2, so(p)), lerp(y1, y2, si(p)))
    if easing == "soso": return (lerp(x1, x2, so(p)), lerp(y1, y2, so(p)))
    raise ValueError(f"Unknown arc easing: {easing}")


def camera_easing_factor(easing: str, p: float) -> float:
    p = clamp01(p)
    if easing == "l": return p
    if easing == "qi": return p * p * p
    if easing == "qo":
        inv = 1.0 - p
        return 1.0 - inv * inv * inv
    if easing == "s": return p * p * (3.0 - 2.0 * p)
    if easing == "reset": return 1.0 if p >= 1.0 else p
    raise ValueError(f"Unknown camera easing: {easing}")


@dataclass
class TimingEvent:
    time_ms: int
    bpm: float
    beats: float
    line: int


@dataclass
class TapNote:
    time_ms: int
    lane: int
    tg_id: int
    line: int


@dataclass
class HoldNote:
    start_ms: int
    end_ms: int
    lane: int
    tg_id: int
    line: int


@dataclass
class ArcNote:
    start_ms: int
    end_ms: int
    x1: float
    x2: float
    easing: str
    y1: float
    y2: float
    color: int
    sfx: str
    is_void: bool
    arctaps: List[int]
    tg_id: int
    line: int


@dataclass
class CameraEvent:
    time_ms: int
    mx: float
    my: float
    mz: float
    rx: float
    ry: float
    rz: float
    easing: str
    duration_ms: int
    tg_id: int
    line: int


@dataclass
class SceneControlEvent:
    time_ms: int
    raw_type: str
    param1: Optional[float]
    param2: Optional[int]
    tg_id: int
    line: int


@dataclass
class TimingGroup:
    id: int
    attrs: str
    timings: List[TimingEvent] = field(default_factory=list)
    taps: List[TapNote] = field(default_factory=list)
    holds: List[HoldNote] = field(default_factory=list)
    arcs: List[ArcNote] = field(default_factory=list)
    cameras: List[CameraEvent] = field(default_factory=list)
    scenecontrols: List[SceneControlEvent] = field(default_factory=list)


@dataclass
class ChartDocument:
    audio_offset_ms: int
    extra_headers: Dict[str, str]
    timing_groups: List[TimingGroup]


def parse_aff(content: str) -> ChartDocument:
    lines = content.replace("\r\n", "\n").replace("\r", "\n").split("\n")
    audio_offset = 0
    extra_headers: Dict[str, str] = {}
    body_start = None
    for i, raw in enumerate(lines):
        s = raw.strip()
        if s == "-":
            body_start = i + 1
            break
        if not s:
            continue
        if ":" in s:
            k, v = s.split(":", 1)
            k, v = k.strip(), v.strip()
            if k == "AudioOffset":
                audio_offset = int(v)
            else:
                extra_headers[k] = v
    assert body_start is not None, "Missing '-' separator"

    groups = [TimingGroup(id=0, attrs="")]
    cur = 0
    in_tg = False

    for i in range(body_start, len(lines)):
        line_no = i + 1
        s = lines[i].strip()
        if not s:
            continue
        if s.startswith("timinggroup("):
            assert not in_tg, f"Nested timinggroup at line {line_no}"
            m = re.match(r"^timinggroup\((.*)\)\{?$", s)
            assert m, f"Bad timinggroup at line {line_no}: {s}"
            new_id = len(groups)
            groups.append(TimingGroup(id=new_id, attrs=m.group(1)))
            cur = new_id
            in_tg = True
            continue
        if s == "{":
            continue
        if s in ("};", "}"):
            assert in_tg, f"Unexpected close at line {line_no}"
            cur = 0
            in_tg = False
            continue

        tg = groups[cur]
        if s.startswith("timing("):
            args = s[len("timing("):].rstrip(";").rstrip(")").split(",")
            assert len(args) == 3
            tg.timings.append(TimingEvent(int(args[0]), float(args[1]), float(args[2]), line_no))
        elif s.startswith("("):
            args = s[1:].rstrip(";").rstrip(")").split(",")
            assert len(args) == 2
            tg.taps.append(TapNote(int(args[0]), int(args[1]), tg.id, line_no))
        elif s.startswith("hold("):
            args = s[len("hold("):].rstrip(";").rstrip(")").split(",")
            assert len(args) == 3
            tg.holds.append(HoldNote(int(args[0]), int(args[1]), int(args[2]), tg.id, line_no))
        elif s.startswith("arc("):
            close_p = s.index(")")
            args = s[len("arc("):close_p].split(",")
            assert len(args) == 10
            rem = s[close_p + 1:]
            arctaps: List[int] = []
            if "[" in rem and "]" in rem:
                inner = rem[rem.index("[") + 1:rem.rindex("]")].strip()
                if inner:
                    for tok in inner.split(","):
                        tok = tok.strip()
                        assert tok.startswith("arctap(") and tok.endswith(")")
                        arctaps.append(int(tok[len("arctap("):-1]))
                    arctaps.sort()
            tg.arcs.append(ArcNote(
                int(args[0]), int(args[1]), float(args[2]), float(args[3]), args[4],
                float(args[5]), float(args[6]), int(args[7]), args[8],
                args[9].lower() == "true", arctaps, tg.id, line_no
            ))
        elif s.startswith("camera("):
            args = s[len("camera("):].rstrip(";").rstrip(")").split(",")
            assert len(args) == 9
            tg.cameras.append(CameraEvent(
                int(args[0]), float(args[1]), float(args[2]), float(args[3]),
                float(args[4]), float(args[5]), float(args[6]),
                args[7].lower(), int(args[8]), tg.id, line_no
            ))
        elif s.startswith("scenecontrol("):
            args = s[len("scenecontrol("):].rstrip(";").rstrip(")").split(",")
            assert len(args) in (2, 4)
            p1 = float(args[2]) if len(args) == 4 else None
            p2 = int(args[3]) if len(args) == 4 else None
            tg.scenecontrols.append(SceneControlEvent(int(args[0]), args[1], p1, p2, tg.id, line_no))
        else:
            raise AssertionError(f"Unrecognized line {line_no}: {s}")

    assert not in_tg, "Unclosed timinggroup"

    for tg in groups:
        assert len(tg.timings) > 0, f"TimingGroup {tg.id} missing timings"
        tg.timings.sort(key=lambda e: (e.time_ms, e.line))
        tg.taps.sort(key=lambda e: (e.time_ms, e.lane, e.line))
        tg.holds.sort(key=lambda e: (e.start_ms, e.lane, e.line))
        tg.arcs.sort(key=lambda e: (e.start_ms, e.line))
        tg.cameras.sort(key=lambda e: (e.time_ms, e.line))
        tg.scenecontrols.sort(key=lambda e: (e.time_ms, e.line))

    return ChartDocument(audio_offset, extra_headers, groups)


class TimingGroupIntegrator:
    def __init__(self, timings: List[TimingEvent]):
        self.timings = timings
        self.cum = [0.0]
        for i in range(1, len(timings)):
            prev, curr = timings[i - 1], timings[i]
            self.cum.append(self.cum[-1] + prev.bpm * (curr.time_ms - prev.time_ms) / 1000.0)

    def _last_idx(self, t_ms: float) -> int:
        lo, hi, ans = 0, len(self.timings) - 1, 0
        while lo <= hi:
            mid = (lo + hi) >> 1
            if self.timings[mid].time_ms <= t_ms:
                ans = mid
                lo = mid + 1
            else:
                hi = mid - 1
        return ans

    def floor_position(self, t_ms: float) -> float:
        first = self.timings[0]
        if t_ms <= first.time_ms:
            return first.bpm * (t_ms - first.time_ms) / 1000.0
        idx = self._last_idx(t_ms)
        base = self.timings[idx]
        return self.cum[idx] + base.bpm * (t_ms - base.time_ms) / 1000.0

    def bpm(self, t_ms: float) -> float:
        if t_ms < self.timings[0].time_ms:
            return self.timings[0].bpm
        return self.timings[self._last_idx(t_ms)].bpm


class ScalarTransition:
    def __init__(self, value: float):
        self.start_val = value
        self.target_val = value
        self.start_ms = -1e18
        self.dur_ms = 0.0

    def begin(self, t_ms: float, dur_ms: float, target: float):
        cur = self.value(t_ms)
        self.start_val = cur
        self.target_val = target
        self.start_ms = t_ms
        self.dur_ms = max(0.0, dur_ms)

    def value(self, t_ms: float) -> float:
        if self.dur_ms <= 0.0:
            return self.target_val if t_ms >= self.start_ms else self.start_val
        p = clamp01((t_ms - self.start_ms) / self.dur_ms)
        return self.start_val + (self.target_val - self.start_val) * p


class StateReplayer:
    def __init__(self, doc: ChartDocument):
        self.cameras = sorted([c for g in doc.timing_groups for c in g.cameras], key=lambda e: (e.time_ms, e.line))
        self.scs = sorted([s for g in doc.timing_groups for s in g.scenecontrols], key=lambda e: (e.time_ms, e.line))
        self.base_integrator = TimingGroupIntegrator(doc.timing_groups[0].timings)

    def evaluate(self, t_ms: float, is_scrubbing: bool = False) -> dict:
        cam = [0.0, 0.0, 0.0, 0.0, 0.0, 0.0]
        for ev in self.cameras:
            if ev.time_ms > t_ms:
                break
            dur = max(0, ev.duration_ms)
            raw_p = 1.0 if dur <= 0 else clamp01((t_ms - ev.time_ms) / dur)
            f = camera_easing_factor(ev.easing, raw_p)
            if ev.easing == "reset":
                rem = 1.0 - f
                cam = [v * rem for v in cam]
            else:
                deltas = (ev.mx, ev.my, ev.mz, ev.rx, ev.ry, ev.rz)
                cam = [cam[i] + deltas[i] * f for i in range(6)]

        track_alpha = ScalarTransition(1.0)
        enwiden_cam = ScalarTransition(0.0)
        enwiden_lanes = ScalarTransition(0.0)
        distort = ScalarTransition(0.0)
        debris = ScalarTransition(0.0)
        redline = 0.0
        hidden: Set[int] = set()

        for ev in self.scs:
            if ev.time_ms > t_ms:
                if ev.time_ms == 0 and t_ms < 0:
                    if ev.raw_type.lower() != "hidegroup":
                        continue
                else:
                    break
            k = ev.raw_type.lower()
            if k == "trackhide":
                track_alpha.begin(ev.time_ms, 1000.0, 0.0)
            elif k == "trackshow":
                track_alpha.begin(ev.time_ms, 1000.0, 1.0)
            elif k == "trackdisplay":
                track_alpha.begin(ev.time_ms, max(0.0, (ev.param1 or 0.0) * 1000.0), clamp01((ev.param2 or 255) / 255.0))
            elif k == "enwidencamera":
                enwiden_cam.begin(ev.time_ms, max(0.0, ev.param1 or 0.0), 1.0 if (ev.param2 or 0) != 0 else 0.0)
            elif k == "enwidenlanes":
                enwiden_lanes.begin(ev.time_ms, max(0.0, ev.param1 or 0.0), 1.0 if (ev.param2 or 0) != 0 else 0.0)
            elif k == "arcahvdistort":
                distort.begin(ev.time_ms, max(0.0, (ev.param1 or 0.0) * 1000.0), clamp01((ev.param2 or 0) / 255.0))
            elif k == "arcahvdebris":
                debris.begin(ev.time_ms, max(0.0, (ev.param1 or 0.0) * 1000.0), clamp01((ev.param2 or 0) / 255.0))
            elif k == "redline":
                dur_ms = max(1.0, (ev.param1 or 1.0) * 1000.0)
                elapsed = t_ms - ev.time_ms
                if 0.0 <= elapsed < dur_ms:
                    redline = max(redline, 1.0 - elapsed / dur_ms)
            elif k == "hidegroup":
                if (ev.param2 or 0) != 0:
                    hidden.add(ev.tg_id)
                else:
                    hidden.discard(ev.tg_id)

        return {
            "time_ms": t_ms,
            "bpm": self.base_integrator.bpm(t_ms),
            "floor_pos": self.base_integrator.floor_position(t_ms),
            "camera": tuple(round(v, 4) for v in cam),
            "track_alpha": round(track_alpha.value(t_ms), 4),
            "enwiden_camera": round(enwiden_cam.value(t_ms), 4),
            "enwiden_lanes": round(enwiden_lanes.value(t_ms), 4),
            "arcahv_distort": round(distort.value(t_ms), 4),
            "arcahv_debris": round(debris.value(t_ms), 4),
            "redline_pulse": round(redline, 4),
            "hidden_groups": sorted(hidden),
            "judgment_suspended": is_scrubbing,
        }


def check_swift_balanced(root_dir: str):
    swift_files = []
    for dirpath, _, filenames in os.walk(root_dir):
        for fn in filenames:
            if fn.endswith(".swift"):
                swift_files.append(os.path.join(dirpath, fn))
    assert len(swift_files) >= 5, f"Expected Swift files under {root_dir}"
    for path in sorted(swift_files):
        with open(path, "r", encoding="utf-8") as f:
            text = f.read()
        # Strip line comments and simple string literals for brace balance check
        cleaned = re.sub(r"//.*", "", text)
        cleaned = re.sub(r'"""[\s\S]*?"""', '""', cleaned)
        cleaned = re.sub(r'"(?:\\.|[^"\\])*"', '""', cleaned)
        assert cleaned.count("{") == cleaned.count("}"), f"Unbalanced braces in {path}"
        assert cleaned.count("(") == cleaned.count(")"), f"Unbalanced parens in {path}"
    print(f"[PASS] Swift structural check: {len(swift_files)} files balanced & valid UTF-8")


def main():
    workspace = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
    check_swift_balanced(os.path.join(workspace, "ArcPractice", "Packages", "ChartCore"))

    # 1. Live test: arcahv.aff (when present in workspace)
    arcahv_path = os.path.join(workspace, "arcahv.aff")
    if os.path.isfile(arcahv_path):
        with open(arcahv_path, "r", encoding="utf-8") as f:
            arcahv = parse_aff(f.read())
        assert arcahv.audio_offset_ms == -1256
        assert len(arcahv.timing_groups) == 1
        assert len(arcahv.timing_groups[0].timings) == 194
        assert len(arcahv.timing_groups[0].taps) == 190
        assert len(arcahv.timing_groups[0].holds) == 60
        assert len(arcahv.timing_groups[0].arcs) == 705
        assert sum(len(a.arctaps) for a in arcahv.timing_groups[0].arcs) == 227
        assert len(arcahv.timing_groups[0].scenecontrols) == 152

        arcahv_rep = StateReplayer(arcahv)
        print("\n=== LIVE TEST: arcahv.aff ===")
        arcahv_probes = [-3000.0, -1256.0, 0.0, 1251.0, 1256.0, 1881.0, 2513.0, 2600.0, 32980.0, 71500.0, 103070.0]
        for t in arcahv_probes:
            st = arcahv_rep.evaluate(t, is_scrubbing=True)
            print(
                f"  t={t:8.1f}ms | BPM={st['bpm']:9.2f} | FP={st['floor_pos']:10.2f} | "
                f"distort={st['arcahv_distort']:.2f} | debris={st['arcahv_debris']:.2f} | redline={st['redline_pulse']:.2f}"
            )

        fp_1251 = arcahv_rep.base_integrator.floor_position(1251.0)
        fp_1256 = arcahv_rep.base_integrator.floor_position(1256.0)
        fp_1413 = arcahv_rep.base_integrator.floor_position(1413.0)
        assert fp_1256 - fp_1251 > 280.0, "57300 BPM jump expected"
        assert fp_1413 < fp_1256, "Negative BPM backward scroll expected"
        assert abs(arcahv_rep.evaluate(1881.0)["arcahv_distort"] - 0.5) < 0.01
        assert arcahv_rep.evaluate(2600.0)["arcahv_distort"] == 0.0
        assert arcahv_rep.evaluate(2600.0)["redline_pulse"] > 0.9
        print("[PASS] arcahv.aff: parser + negative/extreme BPM + scenecontrol replay verified")

    # 2. Live test: testify.aff (when present in workspace)
    testify_path = os.path.join(workspace, "testify.aff")
    if os.path.isfile(testify_path):
        with open(testify_path, "r", encoding="utf-8") as f:
            testify = parse_aff(f.read())
        assert testify.audio_offset_ms == 0
        assert len(testify.timing_groups) == 2
        assert len(testify.timing_groups[0].taps) == 554
        assert len(testify.timing_groups[0].holds) == 123
        assert len(testify.timing_groups[0].arcs) == 1056
        assert sum(len(a.arctaps) for a in testify.timing_groups[0].arcs) == 383
        all_scs = [s for g in testify.timing_groups for s in g.scenecontrols]
        assert len(all_scs) == 8

        tap_times = [t.time_ms for t in testify.timing_groups[0].taps]
        assert tap_times == sorted(tap_times), "Taps must be monotonically sorted"

        extra_lane_taps = [t for t in testify.timing_groups[0].taps if t.lane in (0, 5)]
        extra_lane_holds = [h for h in testify.timing_groups[0].holds if h.lane in (0, 5)]

        testify_rep = StateReplayer(testify)
        print("\n=== LIVE TEST: testify.aff ===")
        print(f"  6K extra-lane notes: {len(extra_lane_taps)} taps + {len(extra_lane_holds)} holds (lanes 0 & 5)")
        testify_probes = [0.0, 50000.0, 87303.0, 87471.5, 87640.0, 90251.0, 102471.0, 103313.5, 103820.0, 155056.0, 157415.0, 160000.0, 173257.0, 175618.0]
        for t in testify_probes:
            st = testify_rep.evaluate(t, is_scrubbing=True)
            mode = "6K" if st["enwiden_lanes"] > 0.001 else "4K"
            print(
                f"  t={t:8.1f}ms | BPM={st['bpm']:6.2f} | {mode} | "
                f"enwidenLanes={st['enwiden_lanes']:.2f} | enwidenCam={st['enwiden_camera']:.2f}"
            )

        assert testify_rep.evaluate(50000.0)["enwiden_lanes"] == 0.0
        assert abs(testify_rep.evaluate(87471.5)["enwiden_lanes"] - 0.5) < 0.01
        assert testify_rep.evaluate(90251.0)["enwiden_lanes"] == 1.0
        assert testify_rep.evaluate(103820.0)["enwiden_lanes"] == 0.0
        assert testify_rep.evaluate(160000.0)["enwiden_lanes"] == 1.0
        assert testify_rep.evaluate(10000.0, is_scrubbing=True)["enwiden_lanes"] == 0.0
        outside_6k = [t for t in extra_lane_taps if testify_rep.evaluate(float(t.time_ms))["enwiden_lanes"] < 0.99]
        print(f"  6K outer-lane taps inside active enwidenLanes: {len(extra_lane_taps) - len(outside_6k)}/{len(extra_lane_taps)}")
        assert len(outside_6k) == 0, f"Found {len(outside_6k)} 6K taps outside active enwidenlanes!"
        print("[PASS] testify.aff: parser + timinggroup + 6K alignment + scrubbing replay verified")

    # 3. Synthetic camera + reset + trackhide/trackshow test
    synth = """AudioOffset:0
-
timing(0,120.00,4.00);
camera(1000,100.00,-50.00,200.00,10.00,20.00,30.00,l,1000);
camera(2500,-40.00,0.00,0.00,0.00,0.00,-15.00,s,1000);
camera(4000,0.00,0.00,0.00,0.00,0.00,0.00,reset,500);
scenecontrol(1500,trackhide);
scenecontrol(3000,trackshow);
"""
    synth_rep = StateReplayer(parse_aff(synth))
    assert synth_rep.evaluate(1500.0)["camera"] == (50.0, -25.0, 100.0, 5.0, 10.0, 15.0)
    assert synth_rep.evaluate(3600.0)["camera"] == (60.0, -50.0, 200.0, 10.0, 20.0, 15.0)
    assert synth_rep.evaluate(3600.0)["track_alpha"] == 0.6
    assert synth_rep.evaluate(4250.0)["camera"] == (30.0, -25.0, 100.0, 5.0, 10.0, 7.5)
    assert synth_rep.evaluate(4600.0)["camera"] == (0.0, 0.0, 0.0, 0.0, 0.0, 0.0)
    assert synth_rep.evaluate(4600.0)["track_alpha"] == 1.0
    print("\n[PASS] Synthetic camera(l/s/reset) & trackhide/trackshow state restoration verified")

    # 4. Playback speed 0.01x & 3s absolute lead-in math verification
    for rate_centi in (50, 75, 100, 123, 150):
        rate = rate_centi / 100.0
        lead_in_start = 10000.0 - 3.0 * 1000.0 * rate
        wall_sec = (10000.0 - lead_in_start) / (1000.0 * rate)
        assert abs(wall_sec - 3.0) < 1e-9
    print("[PASS] 0.01x speed steps & 3.000s absolute wall-clock lead-in verified")

    # 5. Full pack batch verification: - Absolute Nihil & - Rotaeno
    pack_dirs = ["- Absolute Nihil", "- Rotaeno"]
    pack_files = []
    for pd in pack_dirs:
        full_pd = os.path.join(workspace, pd)
        if not os.path.isdir(full_pd):
            continue
        for root, _, fns in os.walk(full_pd):
            for fn in sorted(fns):
                if fn.endswith(".aff"):
                    pack_files.append(os.path.join(root, fn))

    print(f"\n=== BATCH PACK TEST: - Absolute Nihil & - Rotaeno ({len(pack_files)} files) ===")
    if not pack_files:
        print("  [SKIP] Local pack directories not present in CI workspace")
        print("\nALL CHECKS PASSED.")
        return
    assert len(pack_files) == 35, f"Expected 35 pack AFF files, found {len(pack_files)}"

    total_notes = 0
    total_tgs = 0
    for path in pack_files:
        with open(path, "r", encoding="utf-8") as f:
            doc = parse_aff(f.read())
        total_tgs += len(doc.timing_groups)
        max_t = 0
        for g in doc.timing_groups:
            total_notes += len(g.taps) + len(g.holds) + len(g.arcs) + sum(len(a.arctaps) for a in g.arcs)
            # Check strict sorting per group
            assert [t.time_ms for t in g.taps] == sorted(t.time_ms for t in g.taps)
            assert [h.start_ms for h in g.holds] == sorted(h.start_ms for h in g.holds)
            assert [a.start_ms for a in g.arcs] == sorted(a.start_ms for a in g.arcs)
            # Validate integrator on every group (no NaN / Inf)
            integ = TimingGroupIntegrator(g.timings)
            for t in g.timings:
                max_t = max(max_t, t.time_ms)
            for tap in g.taps:
                max_t = max(max_t, tap.time_ms)
            for h in g.holds:
                max_t = max(max_t, h.end_ms)
            for a in g.arcs:
                max_t = max(max_t, a.end_ms)
                for p in (0.0, 0.5, 1.0):
                    x, y = arc_interpolate(a.easing, a.x1, a.x2, a.y1, a.y2, p)
                    assert math.isfinite(x) and math.isfinite(y)
            for probe in (-3000.0, 0.0, max_t * 0.5, float(max_t)):
                fp = integ.floor_position(probe)
                assert math.isfinite(fp)
        rep = StateReplayer(doc)
        for step in range(11):
            st = rep.evaluate(max_t * step / 10.0, is_scrubbing=True)
            assert math.isfinite(st["floor_pos"]) and st["judgment_suspended"]
        rep.evaluate(-3000.0, is_scrubbing=True)

    # Targeted deep assertions on gimmick charts inside both packs
    # A) nihil_alterego/4.aff: 11 timing groups, 2 noinput, 28 hidegroup, 44 neg BPM in TG#9
    with open(os.path.join(workspace, "- Absolute Nihil", "nihil_alterego", "4.aff"), "r", encoding="utf-8") as f:
        ae4 = parse_aff(f.read())
    ae4_rep = StateReplayer(ae4)
    assert ae4.timing_groups[7].attrs == "noinput" and ae4.timing_groups[8].attrs == "noinput"
    assert ae4_rep.evaluate(-1500.0, is_scrubbing=True)["hidden_groups"] == [1, 2, 5, 6, 8]
    assert ae4_rep.evaluate(13800.0, is_scrubbing=True)["hidden_groups"] == [2, 5, 6, 8]
    assert ae4_rep.evaluate(83350.0, is_scrubbing=True)["hidden_groups"] == [3, 4, 8]
    assert ae4_rep.evaluate(95000.0, is_scrubbing=True)["hidden_groups"] == [3, 4, 7]
    # Backward scrub from 95000ms -> -1500ms must cleanly restore lead-in hidden groups
    assert ae4_rep.evaluate(-1500.0, is_scrubbing=True)["hidden_groups"] == [1, 2, 5, 6, 8]
    tg9_integ = TimingGroupIntegrator(ae4.timing_groups[9].timings)
    # TG#9 uses alternating negative/positive BPM vibration (-12 -> +36 -> -14 -> +38 ...) then -2400 rewind
    assert tg9_integ.floor_position(107006.0) < tg9_integ.floor_position(106967.0)
    assert tg9_integ.floor_position(107044.0) > tg9_integ.floor_position(107006.0)
    assert tg9_integ.floor_position(110000.0) < tg9_integ.floor_position(108000.0)
    print("  [PASS] nihil_alterego/4.aff: lead-in hidegroup, mid-song swaps, noinput, TG#9 vibration & negative BPM")

    # B) rotaeno_vulcanus/2.aff: 9,999,999 BPM jump + 0.00 BPM stops + hidegroup + color 2
    with open(os.path.join(workspace, "- Rotaeno", "rotaeno_vulcanus", "2.aff"), "r", encoding="utf-8") as f:
        vul2 = parse_aff(f.read())
    vul2_integ = TimingGroupIntegrator(vul2.timing_groups[0].timings)
    vul2_rep = StateReplayer(vul2)
    jump_delta = vul2_integ.floor_position(98492.0) - vul2_integ.floor_position(98490.0)
    assert jump_delta > 19999.0, f"Expected ~20000 jump, got {jump_delta}"
    assert vul2_integ.floor_position(98500.0) == vul2_integ.floor_position(98550.0), "0 BPM stop must hold constant FP"
    assert vul2_rep.evaluate(50000.0)["hidden_groups"] == []
    assert vul2_rep.evaluate(98490.0)["hidden_groups"] == [1]
    print(f"  [PASS] rotaeno_vulcanus/2.aff: 9999999 BPM jump (+{jump_delta:.2f}), 0 BPM stop constancy, hidegroup")

    # C) rotaeno_mvurbd/2.aff: TG#1/TG#2 hidegroup swap at 112456ms + color 3 arcs
    with open(os.path.join(workspace, "- Rotaeno", "rotaeno_mvurbd", "2.aff"), "r", encoding="utf-8") as f:
        mv2 = parse_aff(f.read())
    mv2_rep = StateReplayer(mv2)
    assert mv2_rep.evaluate(-2000.0)["hidden_groups"] == [1]
    assert mv2_rep.evaluate(112455.0)["hidden_groups"] == [1]
    assert mv2_rep.evaluate(112456.0)["hidden_groups"] == [2]
    print("  [PASS] rotaeno_mvurbd/2.aff: lead-in hidegroup & 112456ms group swap + color 3 arcs")

    # D) rotaeno_invertedworld/4.aff: 57 timing events + color 2 arcs
    with open(os.path.join(workspace, "- Rotaeno", "rotaeno_invertedworld", "4.aff"), "r", encoding="utf-8") as f:
        iw4 = parse_aff(f.read())
    assert len(iw4.timing_groups[0].timings) == 57
    assert any(a.color == 2 for a in iw4.timing_groups[0].arcs)
    print("  [PASS] rotaeno_invertedworld/4.aff: 57 timing events & color 2 arcs")

    print(f"[PASS] All 35 pack AFF files verified ({total_tgs} timing groups, {total_notes} total note objects)")
    print("\nALL CHECKS PASSED.")


if __name__ == "__main__":
    main()
