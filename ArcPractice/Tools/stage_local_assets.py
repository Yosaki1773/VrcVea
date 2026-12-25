#!/usr/bin/env python3
"""
Stages ALL backgrounds (`img/bg/**`), ALL track textures (`img/track*.png`), and all core
gameplay audio, font, note, arc, 3D tap model, and particle assets from a local Arcaea `assets`
directory (e.g. D:\\servers\\arcaea\\assets\\Documents) into:
  1. `ArcPractice/App/BundledSkinAssets/` (gitignored; automatically embedded in local Xcode builds)
  2. `ArcPractice/build/ArcPractice-SkinPack.zip` (ready to import directly in the iOS app via ThemeOverrideView)
"""
from __future__ import annotations

import os
import shutil
import sys
import zipfile

CORE_FIXED_FILES = [
    # Audio SFX
    "audio/tap.wav",
    "audio/arc.wav",
    "audio/track_pure.wav",
    "audio/track_clear.wav",
    "audio/grade_appear.wav",
    "audio/song_confirm.wav",
    "audio/shutter_close.wav",
    "audio/shutter_open.wav",
    "audio/item_click.wav",
    "audio/item_cancel.wav",
    # Fonts (HUD Score, Combo & UI)
    "Fonts/Exo-Regular.ttf",
    "Fonts/Exo-Medium.ttf",
    "Fonts/Exo-SemiBold.ttf",
    "Fonts/GeosansLight.ttf",
    # Lane Hit, Notes, Holds, Arcs & Guides
    "img/lane_hit.png",
    "img/note.png",
    "img/note_dark.png",
    "img/note_hold.png",
    "img/note_hold_hi.png",
    "img/note_hold_dark.png",
    "img/note_hold_dark_hi.png",
    "img/arc_body.png",
    "img/arc_body_hi.png",
    "img/arc_cap.png",
    "img/air_input.png",
    "img/skylabel.png",
    "img/height_indicator.png",
    "img/dot_pm.png",
    "img/dot_fr.png",
    "img/hp_bar_overflow.png",
    "img/hp_bar_overflow_clear.png",
    "img/hp_bar_course_grid.png",
    "img/hp_bar_grade.png",
    "img/bgshape-pause.png",
    "img/burst.png",
    "img/burst_mini.png",
    "img/touch_effect.png",
    # Clear Banners, Shutters & Grade Emblems
    "img/shutter_l.png",
    "img/shutter_r.png",
    "img/songload_shadow.png",
    "img/jacket_shadow.png",
    "img/clear_pure.png",
    "img/clear_full.png",
    "img/clear_normal.png",
    "img/clear_fail.png",
    "img/grade_diamond_back.png",
    "img/grade_diamond_back_light.png",
    "img/grade/explus.png",
    "img/grade/ex.png",
    "img/grade/aa.png",
    "img/grade/a.png",
    "img/grade/b.png",
    "img/grade/c.png",
    "img/grade/d.png",
    # Hit Judgment Badges
    "img/hit_pure.png",
    "img/hit_far.png",
    "img/hit_lost.png",
    # 3D ArcTap Box Textures
    "models/tap_l.png",
    "models/tap_d.png",
    "models/sfx_l_note.jpg",
    "models/sfx_d_note.jpg",
    # 4x4 Hit Explosion Flipbooks & Arc Particle
    "particle/note_light.png",
    "particle/note_conflict.png",
    "particle/note_colorless.png",
    "particle/particle_arc.png",
]


def resolve_assets_root(candidate: str) -> str:
    if os.path.isdir(os.path.join(candidate, "img")):
        return candidate
    docs = os.path.join(candidate, "Documents")
    if os.path.isdir(os.path.join(docs, "img")):
        return docs
    raise FileNotFoundError(f"Could not find 'img/' under {candidate}")


def collect_all_stage_files(src_root: str) -> tuple[list[str], int, int]:
    selected: list[str] = []
    seen: set[str] = set()

    def add(rel: str):
        norm = rel.replace("\\", "/")
        if norm not in seen:
            seen.add(norm)
            selected.append(norm)

    # 1. Core fixed gameplay assets
    for rel in CORE_FIXED_FILES:
        add(rel)

    # 2. ALL track textures (`img/track*.png`)
    track_count = 0
    img_dir = os.path.join(src_root, "img")
    if os.path.isdir(img_dir):
        for fn in sorted(os.listdir(img_dir)):
            if fn.lower().startswith("track") and fn.lower().endswith(".png"):
                add(f"img/{fn}")
                track_count += 1

    # 3. ALL backgrounds recursively under `img/bg/` (including every file in `img/bg/1080/`)
    bg_count = 0
    bg_dir = os.path.join(src_root, "img", "bg")
    if os.path.isdir(bg_dir):
        for dirpath, _, filenames in os.walk(bg_dir):
            for fn in sorted(filenames):
                if fn.lower().endswith((".jpg", ".jpeg", ".png")):
                    full = os.path.join(dirpath, fn)
                    rel = os.path.relpath(full, src_root).replace("\\", "/")
                    add(rel)
                    bg_count += 1

    return selected, track_count, bg_count


def main():
    default_src = r"D:\servers\arcaea\assets"
    src_arg = sys.argv[1] if len(sys.argv) > 1 else default_src
    src_root = resolve_assets_root(src_arg)

    project_root = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
    bundled_dir = os.path.join(project_root, "App", "BundledSkinAssets")
    build_dir = os.path.join(project_root, "build")
    zip_out = os.path.join(build_dir, "ArcPractice-SkinPack.zip")

    os.makedirs(bundled_dir, exist_ok=True)
    os.makedirs(build_dir, exist_ok=True)

    all_files, track_count, bg_count = collect_all_stage_files(src_root)
    copied = 0
    missing = []
    total_bytes = 0

    with zipfile.ZipFile(zip_out, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for rel in all_files:
            src_path = os.path.join(src_root, *rel.split("/"))
            if not os.path.isfile(src_path):
                missing.append(rel)
                continue
            dst_path = os.path.join(bundled_dir, *rel.split("/"))
            os.makedirs(os.path.dirname(dst_path), exist_ok=True)
            shutil.copy2(src_path, dst_path)
            zf.write(src_path, arcname=f"ArcPracticeSkin/{rel}")
            copied += 1
            total_bytes += os.path.getsize(src_path)

    zip_mb = os.path.getsize(zip_out) / (1024.0 * 1024.0)
    raw_mb = total_bytes / (1024.0 * 1024.0)
    print(
        f"[PASS] Staged {copied} assets ({bg_count} backgrounds, {track_count} track textures, {raw_mb:.2f} MB raw) "
        f"into {bundled_dir}"
    )
    print(f"[PASS] Built full-background iOS skin archive: {zip_out} ({zip_mb:.2f} MB)")
    if missing:
        print(f"[INFO] Missing optional files ({len(missing)}): {', '.join(missing)}")


if __name__ == "__main__":
    main()
