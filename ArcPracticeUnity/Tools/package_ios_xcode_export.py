#!/usr/bin/env python3
"""
Verifies and packages an exported Unity iOS Xcode project (ArcPracticeUnity/Builds/iOS-Xcode)
into a compressed tar.gz archive suitable for uploading to a GitHub Release asset and building
on GitHub Actions macos-latest via `.github/workflows/unity-ios-unsigned-ipa.yml`.

Automatically sets POSIX executable bits (+x) on `.sh` helper scripts inside the tarball so
Windows-exported Unity Xcode projects run cleanly on macOS without permission errors.
"""

from __future__ import annotations

import argparse
import hashlib
import os
import stat
import sys
import tarfile
from pathlib import Path

from verify_ios_xcode_export import verify_export


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def is_posix_executable(path: Path) -> bool:
    if path.suffix == ".sh" or path.name in ("MapFileParser", "il2cpp", "il2cpp-compile", "bee_backend", "UnityLinker", "UnityLinkerOld", "Analytics", "createdump"):
        return True
    try:
        with path.open("rb") as f:
            magic = f.read(4)
        return magic in (b"\xcf\xfa\xed\xfe", b"\xca\xfe\xba\xbe", b"\xfe\xed\xfa\xcf", b"#!/b", b"#!/u")
    except OSError:
        return False


def main() -> int:
    repo_unity = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser(description="Package Unity iOS Xcode export for GitHub Actions macos-latest.")
    parser.add_argument(
        "--source",
        default=str(repo_unity / "Builds" / "iOS-Xcode"),
        help="Exported Unity iOS Xcode directory",
    )
    parser.add_argument(
        "--output",
        default=str(repo_unity / "Builds" / "ArcPractice-Unity-Xcode.tar.gz"),
        help="Destination .tar.gz archive path",
    )
    parser.add_argument("--skip-verify", action="store_true", help="Skip preflight verification")
    args = parser.parse_args()

    src_dir = Path(args.source).resolve()
    out_file = Path(args.output).resolve()

    if not args.skip_verify:
        errors = verify_export(src_dir)
        if errors:
            print("Preflight verification failed; aborting packaging:")
            for err in errors:
                print(f"  [ERROR] {err}")
            return 1

    out_file.parent.mkdir(parents=True, exist_ok=True)
    if out_file.exists():
        out_file.unlink()

    print(f"Packaging '{src_dir}' -> '{out_file}' ...")
    file_count = 0
    packed_il2cpp = False

    with tarfile.open(out_file, "w:gz", compresslevel=6) as tf:
        for root, dirs, files in os.walk(src_dir):
            dirs.sort()
            files.sort()
            cur = Path(root)
            # Only skip top-level Xcode build output folders (never skip Il2CppOutputProject/IL2CPP/build!)
            if cur == src_dir:
                dirs[:] = [d for d in dirs if d not in ("DerivedData", "build", "Il2CppTempDirArtifacts")]
            dirs[:] = [d for d in dirs if d != "xcuserdata"]
            for name in files:
                full_path = cur / name
                rel_path = full_path.relative_to(src_dir).as_posix()
                if rel_path == "Il2CppOutputProject/IL2CPP/build/deploy_arm64/il2cpp":
                    packed_il2cpp = True
                arcname = f"ArcPractice-Xcode/{rel_path}"
                info = tf.gettarinfo(str(full_path), arcname=arcname)
                if is_posix_executable(full_path):
                    info.mode = stat.S_IFREG | 0o755
                else:
                    info.mode = stat.S_IFREG | 0o644
                with full_path.open("rb") as f:
                    tf.addfile(info, f)
                file_count += 1

    if not packed_il2cpp:
        print("ERROR: Expected Il2CppOutputProject/IL2CPP/build/deploy_arm64/il2cpp was not packed into archive!")
        return 1

    digest = sha256_file(out_file)
    size_mb = out_file.stat().st_size / (1024 * 1024)
    print(f"Done! Packed {file_count} files -> {out_file} ({size_mb:.1f} MB)")
    print(f"SHA-256: {digest}")
    print("\nNext steps to build unsigned arm64 .ipa on GitHub Actions (macos-latest):")
    print(f'  1) Upload archive to a GitHub Release (e.g. tag "xcode-v1.0.0"):')
    print(f'     gh release create xcode-v1.0.0 "{out_file}" --title "Unity Xcode Export v1.0.0" --prerelease')
    print('  2) Trigger Actions workflow "Build Unity Unsigned iOS IPA" (auto-runs on xcode-v* release, or manual dispatch):')
    print('     gh workflow run unity-ios-unsigned-ipa.yml -f release_tag=xcode-v1.0.0 -f configuration=Release')
    return 0


if __name__ == "__main__":
    sys.exit(main())
