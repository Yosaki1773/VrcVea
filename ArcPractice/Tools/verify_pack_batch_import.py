#!/usr/bin/env python3
"""
Live batch-import verification against real external pack folders:
  - Absolute Nihil/ (5 songs, 17 AFF files, 5 base.ogg, 10 jackets)
  - Rotaeno/        (5 songs, 18 AFF files, 5 base.ogg, 10 jackets)
Tests:
  1. Pack name normalization ("- Rotaeno" -> "rotaeno" / "Rotaeno", "- Absolute Nihil" -> "absolute_nihil" / "Absolute Nihil")
  2. Direct external pack folder import (both packs -> 10 songs, 35 AFF charts, UTF-8 4-space songlist & packlist)
  3. Multi-song pack ZIP import (- Rotaeno.zip) + preserving existing song title & artist on re-import
  4. Single-step atomic Undo rolling back an entire 5-song batch import cleanly
"""
from __future__ import annotations

import json
import os
import re
import shutil
import sys
import tempfile
import zipfile

sys.path.insert(0, os.path.dirname(__file__))
from verify_aff_core import parse_aff
from verify_audio_sync import inspect_ogg_vorbis

BUILT_IN_BGS = {
    "base_light", "base_conflict", "single_light", "single_conflict",
    "vs_light", "vs_conflict", "nihil_light", "nihil_conflict",
    "rotaeno_light", "rotaeno_conflict", "finale_light", "finale_conflict",
}


def normalize_pack_name(raw_name: str):
    display = raw_name.strip().lstrip("-_ ").strip()
    slug = re.sub(r"[^a-z0-9]+", "_", display.lower()).strip("_") or "imported_pack"
    return slug, display


def humanize_title(song_id: str, pack_id: str) -> str:
    core = song_id
    for pref in (f"{pack_id}_", "nihil_", "rotaeno_"):
        if core.lower().startswith(pref):
            core = core[len(pref):]
            break
    parts = [p[:1].upper() + p[1:] for p in core.split("_") if p]
    return " ".join(parts) or song_id


def is_valid_jpeg_or_png(path: str) -> bool:
    with open(path, "rb") as f:
        h = f.read(8)
    return h[:3] == b"\xff\xd8\xff" or h[:8] == b"\x89PNG\r\n\x1a\n"


def discover_song_folders(root: str):
    entries = sorted(e for e in os.listdir(root) if not e.startswith(".") and e != "__MACOSX")
    if any(os.path.isfile(os.path.join(root, e)) and e.lower().endswith(".aff") for e in entries):
        return [root]
    found = []
    for e in entries:
        sub = os.path.join(root, e)
        if os.path.isdir(sub):
            sub_entries = os.listdir(sub)
            if any(os.path.isfile(os.path.join(sub, f)) and f.lower().endswith(".aff") for f in sub_entries):
                found.append(sub)
            else:
                found.extend(discover_song_folders(sub))
    return sorted(found, key=lambda p: os.path.basename(p))


class SandboxLibrary:
    def __init__(self, root: str):
        self.root = root
        self.songs_dir = os.path.join(root, "songs")
        self.inbox_dir = os.path.join(root, "Inbox")
        os.makedirs(self.songs_dir, exist_ok=True)
        os.makedirs(self.inbox_dir, exist_ok=True)
        self.songlist_path = os.path.join(self.songs_dir, "songlist")
        self.packlist_path = os.path.join(self.songs_dir, "packlist")
        self.songs = []
        self.packs = [{"id": "base", "name_localized": {"en": "Default Pack", "zh-Hans": "默认曲包"}, "category": "default"}]
        self.undo_snapshot = None
        self.save()

    def save(self):
        s_bytes = (json.dumps({"songs": self.songs}, ensure_ascii=False, indent=4) + "\n").encode("utf-8")
        p_bytes = (json.dumps({"packs": self.packs}, ensure_ascii=False, indent=4) + "\n").encode("utf-8")
        assert not s_bytes.startswith(b"\xef\xbb\xbf")
        with open(self.songlist_path, "wb") as f:
            f.write(s_bytes)
        with open(self.packlist_path, "wb") as f:
            f.write(p_bytes)

    def import_pack_folder(self, folder_path: str, override_pack_name: str | None = None):
        song_dirs = discover_song_folders(folder_path)
        assert len(song_dirs) > 0, f"No song folders under {folder_path}"
        raw_name = override_pack_name or os.path.basename(folder_path.rstrip("/\\"))
        pack_id, pack_display = normalize_pack_name(raw_name)

        prev_songs = json.loads(json.dumps(self.songs))
        prev_packs = json.loads(json.dumps(self.packs))
        created_dirs = []
        did_create_pack = not any(p["id"] == pack_id for p in self.packs)
        if did_create_pack:
            self.packs.append({
                "id": pack_id,
                "name_localized": {"en": pack_display, "zh-Hans": pack_display},
                "category": "default",
            })

        imported = []
        for sdir in song_dirs:
            song_id = os.path.basename(sdir)
            files = sorted(f for f in os.listdir(sdir) if os.path.isfile(os.path.join(sdir, f)))
            affs = [f for f in files if f.lower().endswith(".aff")]
            assert affs, f"Missing AFF in {song_id}"
            bpm_base = 120.0
            diffs = []
            for aff_name in affs:
                with open(os.path.join(sdir, aff_name), "r", encoding="utf-8") as f:
                    doc = parse_aff(f.read())
                if doc.timing_groups[0].timings and doc.timing_groups[0].timings[0].bpm > 0:
                    bpm_base = doc.timing_groups[0].timings[0].bpm
                rc = int(os.path.splitext(aff_name)[0])
                diffs.append({"ratingClass": rc, "chartDesigner": "", "jacketDesigner": "", "rating": 1})

            ogg_path = os.path.join(sdir, "base.ogg")
            assert os.path.isfile(ogg_path), f"Missing base.ogg in {song_id}"
            meta = inspect_ogg_vorbis(ogg_path)
            assert meta["channels"] == 2 and meta["sample_rate"] == 44100

            jackets = [f for f in files if f.lower() in ("1080_base.jpg", "1080_base_256.jpg", "base.jpg", "base_256.jpg")]
            assert jackets, f"Missing jacket in {song_id}"
            for jf in jackets:
                assert is_valid_jpeg_or_png(os.path.join(sdir, jf)), f"Invalid image {jf}"

            bg_name = "base_light"
            assert bg_name in BUILT_IN_BGS

            dest_dir = os.path.join(self.songs_dir, song_id)
            existed = os.path.isdir(dest_dir)
            os.makedirs(dest_dir, exist_ok=True)
            if not existed:
                created_dirs.append(dest_dir)
            for fn in files:
                shutil.copy2(os.path.join(sdir, fn), os.path.join(dest_dir, fn))

            existing_idx = next((i for i, s in enumerate(self.songs) if s["id"] == song_id), None)
            if existing_idx is not None:
                preserved = True
                entry = self.songs[existing_idx]
                existing_rcs = {d["ratingClass"] for d in entry["difficulties"]}
                for d in diffs:
                    if d["ratingClass"] not in existing_rcs:
                        entry["difficulties"].append(d)
                entry["difficulties"].sort(key=lambda d: d["ratingClass"])
            else:
                preserved = False
                entry = {
                    "id": song_id,
                    "title_localized": {"en": humanize_title(song_id, pack_id)},
                    "artist": "Unknown Artist",
                    "bpm": str(int(round(bpm_base))),
                    "bpm_base": bpm_base,
                    "set": pack_id,
                    "category": "default",
                    "bg": bg_name,
                    "difficulties": sorted(diffs, key=lambda d: d["ratingClass"]),
                }
                self.songs.append(entry)

            imported.append((song_id, len(affs), preserved))

        self.undo_snapshot = (prev_songs, prev_packs, created_dirs)
        self.save()
        return pack_id, pack_display, did_create_pack, imported

    def import_pack_zip(self, zip_path: str):
        with tempfile.TemporaryDirectory() as stage:
            with zipfile.ZipFile(zip_path, "r") as zf:
                for member in zf.namelist():
                    norm = os.path.normpath(member)
                    assert not norm.startswith("..") and not os.path.isabs(norm), f"Zip-Slip blocked: {member}"
                zf.extractall(stage)
            top = [e for e in os.listdir(stage) if not e.startswith(".") and e != "__MACOSX"]
            if len(top) == 1 and os.path.isdir(os.path.join(stage, top[0])):
                return self.import_pack_folder(os.path.join(stage, top[0]), override_pack_name=top[0])
            return self.import_pack_folder(stage, override_pack_name=os.path.splitext(os.path.basename(zip_path))[0])

    def undo(self):
        assert self.undo_snapshot is not None
        prev_songs, prev_packs, created_dirs = self.undo_snapshot
        for d in created_dirs:
            shutil.rmtree(d, ignore_errors=True)
        self.songs = prev_songs
        self.packs = prev_packs
        self.undo_snapshot = None
        self.save()


def main():
    workspace = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
    assert normalize_pack_name("- Rotaeno") == ("rotaeno", "Rotaeno")
    assert normalize_pack_name("- Absolute Nihil") == ("absolute_nihil", "Absolute Nihil")

    nihil_dir = os.path.join(workspace, "- Absolute Nihil")
    rotaeno_dir = os.path.join(workspace, "- Rotaeno")
    if not (os.path.isdir(nihil_dir) and os.path.isdir(rotaeno_dir)):
        print("[SKIP] Local pack directories not present in CI workspace")
        print("BATCH PACK IMPORT CHECKS PASSED (normalization only).")
        return

    with tempfile.TemporaryDirectory() as tmp:
        lib = SandboxLibrary(tmp)

        # 1. Direct external folder import: - Absolute Nihil & - Rotaeno
        p1_id, p1_name, p1_new, p1_songs = lib.import_pack_folder(nihil_dir)
        assert p1_id == "absolute_nihil" and p1_name == "Absolute Nihil" and p1_new
        assert len(p1_songs) == 5 and sum(x[1] for x in p1_songs) == 17
        print(f"[PASS] Folder import '- Absolute Nihil' -> pack='{p1_id}' ({p1_name}), 5 songs, 17 AFF charts")

        p2_id, p2_name, p2_new, p2_songs = lib.import_pack_folder(rotaeno_dir)
        assert p2_id == "rotaeno" and p2_name == "Rotaeno" and p2_new
        assert len(p2_songs) == 5 and sum(x[1] for x in p2_songs) == 18
        print(f"[PASS] Folder import '- Rotaeno'        -> pack='{p2_id}' ({p2_name}), 5 songs, 18 AFF charts")

        # Verify generated songlist is strict UTF-8 (no BOM) + 4-space indentation with all 10 songs
        raw_songlist = open(lib.songlist_path, "rb").read()
        assert not raw_songlist.startswith(b"\xef\xbb\xbf")
        sl_text = raw_songlist.decode("utf-8")
        assert '\n    "songs": [\n        {\n            "id": "' in sl_text
        assert len(lib.songs) == 10 and len(lib.packs) == 3

        # 2. Single-step atomic Undo rolls back the entire 5-song Rotaeno batch import cleanly
        lib.undo()
        assert len(lib.songs) == 5
        assert not any(p["id"] == "rotaeno" for p in lib.packs)
        assert not os.path.exists(os.path.join(lib.songs_dir, "rotaeno_vulcanus"))
        assert os.path.isdir(os.path.join(lib.songs_dir, "nihil_alterego"))
        print("[PASS] Single-step atomic Undo rolled back all 5 Rotaeno songs, pack & asset folders while preserving Absolute Nihil")

        # 3. Multi-song pack ZIP import (- Rotaeno.zip) + re-import metadata preservation
        zip_path = os.path.join(tmp, "- Rotaeno.zip")
        with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
            for root_dir, _, fns in os.walk(rotaeno_dir):
                for fn in sorted(fns):
                    full = os.path.join(root_dir, fn)
                    rel = os.path.relpath(full, workspace)
                    zf.write(full, arcname=rel)

        z_id, z_name, z_new, z_songs = lib.import_pack_zip(zip_path)
        assert z_id == "rotaeno" and z_new and len(z_songs) == 5 and sum(x[1] for x in z_songs) == 18

        # Customize title & artist on rotaeno_vulcanus, then re-import - Rotaeno.zip
        vul = next(s for s in lib.songs if s["id"] == "rotaeno_vulcanus")
        vul["title_localized"] = {"en": "Vulcanus", "zh-Hans": "Vulcanus"}
        vul["artist"] = "Team Grimoire"
        lib.save()

        _, _, z_new2, z_songs2 = lib.import_pack_zip(zip_path)
        assert not z_new2 and all(x[2] is True for x in z_songs2), "All 5 existing songs must preserve metadata on re-import"
        vul_after = next(s for s in lib.songs if s["id"] == "rotaeno_vulcanus")
        assert vul_after["title_localized"]["en"] == "Vulcanus" and vul_after["artist"] == "Team Grimoire"
        print("[PASS] Multi-song ZIP '- Rotaeno.zip' imported (5 songs / 18 AFF) & re-import preserved title/artist 100%")

        # Print resulting songlist summary
        print("\n=== IMPORTED 10-SONG CATALOG SUMMARY ===")
        for s in lib.songs:
            rcs = [d["ratingClass"] for d in s["difficulties"]]
            print(f"  pack={s['set']:15s} | id={s['id']:25s} | title={s['title_localized']['en']:18s} | BPM={s['bpm']:>3s} | diffs={rcs}")

    print("\nALL BATCH PACK IMPORT CHECKS PASSED.")


if __name__ == "__main__":
    main()
