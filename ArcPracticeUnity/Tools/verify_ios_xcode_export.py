#!/usr/bin/env python3
"""
Cross-platform preflight verifier for an exported Unity 6 iOS Xcode project.
Validates:
  1. Info.plist required iPadOS 16+ / TrollStore / ProMotion / Landscape keys
  2. Unity-iPhone.xcodeproj/project.pbxproj frameworks, C++17, no Bitcode, native plugins
  3. Native C/C++/Obj-C++ source files (Signalsmith Stretch 1.3.2, stb_vorbis, iOSDocumentPicker.mm)
  4. iOSDocumentPicker.mm uses extern "C" for UnitySendMessage/UnityGetGLViewController
     and strictly separates ZIP vs Folder pickers
  5. Reports total size and any files > 100 MB (GitHub non-LFS limit)
"""

from __future__ import annotations

import argparse
import os
import plistlib
import sys
from pathlib import Path

REQUIRED_TRUE_BOOL_KEYS = [
    "UIFileSharingEnabled",
    "LSSupportsOpeningDocumentsInPlace",
    "UISupportsDocumentBrowser",
    "UIRequiresFullScreen",
    "UIStatusBarHidden",
    "CADisableMinimumFrameDurationOnPhone",
]

REQUIRED_ORIENTATIONS = {
    "UIInterfaceOrientationLandscapeLeft",
    "UIInterfaceOrientationLandscapeRight",
}

REQUIRED_PBX_TOKENS = [
    "UniformTypeIdentifiers.framework",
    "gnu++17",
    "ENABLE_BITCODE = NO",
    "iOSDocumentPicker.mm",
    "arc_signalsmith_dsp.cpp",
    "arc_stb_vorbis_bridge.c",
    "stb_vorbis.c",
]

REQUIRED_PLUGIN_FILES = [
    "Libraries/Plugins/iOS/iOSDocumentPicker.mm",
    "Libraries/Plugins/iOS/ArcPracticeAudio/arc_signalsmith_dsp.cpp",
    "Libraries/Plugins/iOS/ArcPracticeAudio/arc_stb_vorbis_bridge.c",
    "Libraries/Plugins/iOS/ArcPracticeAudio/stb_vorbis.c",
    "Libraries/Plugins/iOS/ArcPracticeAudio/signalsmith-stretch.h",
    "Libraries/Plugins/iOS/ArcPracticeAudio/include/arc_signalsmith_dsp.h",
    "Libraries/Plugins/iOS/ArcPracticeAudio/include/arc_stb_vorbis_bridge.h",
    "Libraries/Plugins/iOS/ArcPracticeAudio/signalsmith-linear/stft.h",
]

REQUIRED_RUNTIME_SHADERS = [
    b"ArcPractice/Track",
    b"ArcPractice/Note",
    b"ArcPractice/Arc",
    b"ArcPractice/ArcTap",
    b"ArcPractice/AlphaVfx",
    b"ArcPractice/AdditiveVfx",
    b"ArcPractice/Background",
    b"ArcPractice/BitmapText",
]


def verify_export(xcode_dir: Path) -> list[str]:
    errors: list[str] = []

    if not xcode_dir.is_dir():
        return [f"Export directory does not exist: {xcode_dir}"]

    # 1. Info.plist
    plist_path = xcode_dir / "Info.plist"
    if not plist_path.is_file():
        errors.append(f"Missing Info.plist: {plist_path}")
    else:
        try:
            with plist_path.open("rb") as f:
                plist = plistlib.load(f)
        except Exception as exc:
            errors.append(f"Failed to parse Info.plist: {exc}")
            plist = {}

        for key in REQUIRED_TRUE_BOOL_KEYS:
            val = plist.get(key)
            if val is not True:
                errors.append(f"Info.plist key '{key}' must be True, got {val!r}")

        for orient_key in ("UISupportedInterfaceOrientations", "UISupportedInterfaceOrientations~ipad"):
            orients = set(plist.get(orient_key) or [])
            if not REQUIRED_ORIENTATIONS.issubset(orients):
                errors.append(f"Info.plist '{orient_key}' missing landscape orientations: {sorted(orients)}")
            portrait_orients = [o for o in orients if "Portrait" in o]
            if portrait_orients:
                errors.append(f"Info.plist '{orient_key}' should be landscape-only, found: {portrait_orients}")

    # 2. Unity-iPhone.xcodeproj/project.pbxproj
    pbx_path = xcode_dir / "Unity-iPhone.xcodeproj" / "project.pbxproj"
    if not pbx_path.is_file():
        errors.append(f"Missing project.pbxproj: {pbx_path}")
    else:
        pbx_text = pbx_path.read_text(encoding="utf-8", errors="replace")
        for token in REQUIRED_PBX_TOKENS:
            if token not in pbx_text:
                errors.append(f"project.pbxproj missing expected entry: {token}")

    # 3. Native plugin files
    for rel in REQUIRED_PLUGIN_FILES:
        full = xcode_dir / rel
        if not full.is_file():
            errors.append(f"Missing exported native plugin file: {rel}")

    # 4. iOSDocumentPicker.mm extern "C" and separated pickers check
    picker_path = xcode_dir / "Libraries/Plugins/iOS/iOSDocumentPicker.mm"
    if picker_path.is_file():
        picker_text = picker_path.read_text(encoding="utf-8", errors="replace")
        if 'extern "C"' not in picker_text:
            errors.append("iOSDocumentPicker.mm missing extern \"C\" linkage block")
        if "@[UTTypeZIP, UTTypeArchive]" not in picker_text:
            errors.append("iOSDocumentPicker.mm missing separated ZIP UTType list")
        if "@[UTTypeFolder]" not in picker_text:
            errors.append("iOSDocumentPicker.mm missing separated Folder UTType list")

    # 5. Unity runtime & IL2CPP toolchain layout sanity
    for must_exist in (
        "Classes",
        "Data",
        "Libraries",
        "UnityFramework",
        "Il2CppOutputProject/IL2CPP/build/deploy_arm64/il2cpp",
        "Il2CppOutputProject/IL2CPP/build/deploy_arm64/il2cpp-compile",
        "Il2CppOutputProject/IL2CPP/build/deploy_arm64/bee_backend/mac-arm64/bee_backend",
    ):
        if not (xcode_dir / must_exist).exists():
            errors.append(f"Missing required Unity iOS path: {must_exist}")

    # 6. Verify all custom ArcPractice/* runtime shaders survived Unity stripping in Data/
    data_dir = xcode_dir / "Data"
    if data_dir.is_dir():
        found_shaders: set[bytes] = set()
        for entry in data_dir.iterdir():
            if not entry.is_file():
                continue
            name_l = entry.name.lower()
            if not (
                name_l.startswith("globalgamemanagers")
                or name_l.startswith("resources.assets")
                or name_l.startswith("sharedassets")
                or name_l == "level0"
            ):
                continue
            try:
                blob = entry.read_bytes()
            except OSError:
                continue
            for shader_name in REQUIRED_RUNTIME_SHADERS:
                if shader_name in blob:
                    found_shaders.add(shader_name)
        for shader_name in REQUIRED_RUNTIME_SHADERS:
            if shader_name not in found_shaders:
                errors.append(
                    f"Missing custom runtime shader '{shader_name.decode()}' in exported Data/ assets "
                    "(ensure it is in ProjectSettings/GraphicsSettings.asset AlwaysIncludedShaders)"
                )

    return errors


def summarize_sizes(xcode_dir: Path) -> None:
    total_bytes = 0
    file_count = 0
    large_files: list[tuple[int, str]] = []
    for root, _, files in os.walk(xcode_dir):
        for name in files:
            fp = Path(root) / name
            try:
                sz = fp.stat().st_size
            except OSError:
                continue
            total_bytes += sz
            file_count += 1
            if sz >= 50 * 1024 * 1024:
                large_files.append((sz, str(fp.relative_to(xcode_dir))))

    print(f"Export size summary: {file_count} files, {total_bytes / (1024 * 1024):.1f} MB total")
    if large_files:
        print("Large files (>= 50 MB):")
        for sz, rel in sorted(large_files, reverse=True):
            print(f"  - {sz / (1024 * 1024):.1f} MB  {rel}")


def main() -> int:
    parser = argparse.ArgumentParser(description="Verify exported Unity iOS Xcode project.")
    parser.add_argument(
        "xcode_dir",
        nargs="?",
        default=str(Path(__file__).resolve().parent.parent / "Builds" / "iOS-Xcode"),
        help="Path to exported Unity iOS Xcode project directory",
    )
    args = parser.parse_args()
    xcode_dir = Path(args.xcode_dir).resolve()
    print(f"Verifying Unity iOS Xcode export at: {xcode_dir}")

    errors = verify_export(xcode_dir)
    if xcode_dir.is_dir():
        summarize_sizes(xcode_dir)

    if errors:
        print("\nVERIFICATION FAILED:")
        for err in errors:
            print(f"  [ERROR] {err}")
        return 1

    print("\nVERIFICATION PASSED: All Info.plist, PBXProject, C++17, and native plugin checks succeeded.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
