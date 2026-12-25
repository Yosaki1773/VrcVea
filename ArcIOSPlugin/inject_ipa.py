#!/usr/bin/env python3
"""
inject_ipa.py - Minimal offline LC_LOAD_DYLIB injector for original.ipa (Arcaea iOS 6.0.0, ARM64).

What it does:
  1. Never modifies original.ipa in place; writes a new output .ipa.
  2. Copies the compiled ARM64 ArcPracticePlugin.dylib into Payload/Arc-mobile.app/Frameworks/.
  3. Patches Payload/Arc-mobile.app/Arc-mobile Mach-O header:
       - Strips stale LC_CODE_SIGNATURE and trims its blob at EOF (updating __LINKEDIT sizes).
       - Appends LC_LOAD_DYLIB for "@rpath/ArcPracticePlugin.dylib" into the existing free
         header padding (21 KB available before __text at 0x76f0).
       - Leaves __TEXT and __DATA 100% untouched (0 bytes modified).
  4. Enables UIFileSharingEnabled & LSSupportsOpeningDocumentsInPlace in Info.plist so probe logs
     are visible in the iOS Files app, and removes stale _CodeSignature entries.
  5. Runs a structural Mach-O verification pass before writing the final .ipa.
"""

import argparse
import os
import plistlib
import shutil
import struct
import subprocess
import sys
import tempfile
import zipfile

MH_MAGIC_64 = 0xFEEDFACF
LC_LOAD_DYLIB = 0x0000000C
LC_ID_DYLIB = 0x0000000D
LC_SEGMENT_64 = 0x00000019
LC_CODE_SIGNATURE = 0x0000001D
LC_RPATH = 0x8000001C

DYLIB_INSTALL_NAME = "@rpath/ArcPracticePlugin.dylib"
APP_BUNDLE_PREFIX = "Payload/Arc-mobile.app/"
MAIN_BIN_REL = APP_BUNDLE_PREFIX + "Arc-mobile"
INFO_PLIST_REL = APP_BUNDLE_PREFIX + "Info.plist"
DYLIB_REL = APP_BUNDLE_PREFIX + "Frameworks/ArcPracticePlugin.dylib"


def align_up(val: int, alignment: int) -> int:
    return (val + alignment - 1) & ~(alignment - 1)


def validate_dylib(dylib_bytes: bytes) -> None:
    if len(dylib_bytes) < 32:
        raise ValueError("Dylib file is too small to be a valid Mach-O binary.")
    magic, cputype, _sub, filetype, ncmds, sizeofcmds, _flags, _res = struct.unpack("<IIIIIIII", dylib_bytes[:32])
    if magic != MH_MAGIC_64:
        raise ValueError(f"Expected 64-bit Mach-O dylib (0xfeedfacf), got {hex(magic)}.")
    if cputype != 0x0100000C:  # CPU_TYPE_ARM64
        raise ValueError(f"Expected ARM64 dylib (0x100000c), got {hex(cputype)}.")
    if filetype != 0x6:  # MH_DYLIB
        raise ValueError(f"Expected MH_DYLIB (0x6), got {hex(filetype)}.")

    off = 32
    found_id = None
    for _ in range(ncmds):
        cmd, cmdsize = struct.unpack("<II", dylib_bytes[off : off + 8])
        if cmd == LC_ID_DYLIB:
            stroff = struct.unpack("<I", dylib_bytes[off + 8 : off + 12])[0]
            found_id = dylib_bytes[off + stroff : off + cmdsize].split(b"\x00", 1)[0].decode("ascii", errors="ignore")
            break
        off += cmdsize

    if found_id != DYLIB_INSTALL_NAME:
        raise ValueError(f"Dylib LC_ID_DYLIB must be '{DYLIB_INSTALL_NAME}', got '{found_id}'.")


def patch_macho_add_dylib(raw: bytes, install_name: str = DYLIB_INSTALL_NAME) -> bytes:
    buf = bytearray(raw)
    magic, cputype, cpusubtype, filetype, ncmds, sizeofcmds, flags, reserved = struct.unpack("<IIIIIIII", buf[:32])
    if magic != MH_MAGIC_64 or cputype != 0x0100000C:
        raise ValueError(f"Unsupported main binary header: magic={hex(magic)}, cputype={hex(cputype)}")

    off = 32
    cmds_end = 32 + sizeofcmds
    first_section_foff = len(buf)
    linkedit_cmd_off = None
    linkedit_foff = None
    codesig_cmd_idx = None
    codesig_cmd_off = None
    codesig_cmd_size = None
    codesig_data_off = None
    codesig_data_size = None
    has_rpath_frameworks = False

    for idx in range(ncmds):
        cmd, cmdsize = struct.unpack("<II", buf[off : off + 8])
        if cmd == LC_SEGMENT_64:
            segname = buf[off + 8 : off + 24].rstrip(b"\x00").decode("ascii", errors="ignore")
            vmaddr, vmsize, fileoff, filesize, _maxp, _initp, nsects, _sflags = struct.unpack(
                "<QQQQIIII", buf[off + 24 : off + 72]
            )
            if segname == "__LINKEDIT":
                linkedit_cmd_off = off
                linkedit_foff = fileoff
            soff = off + 72
            for _ in range(nsects):
                _sname, _seg, _addr, s_size, s_foff = struct.unpack("<16s16sQQI", buf[soff : soff + 52])
                if s_size > 0 and s_foff > 0 and s_foff < first_section_foff:
                    first_section_foff = s_foff
                soff += 80
        elif cmd == LC_LOAD_DYLIB:
            stroff = struct.unpack("<I", buf[off + 8 : off + 12])[0]
            name = buf[off + stroff : off + cmdsize].split(b"\x00", 1)[0].decode("ascii", errors="ignore")
            if name == install_name:
                raise ValueError(f"Binary already contains LC_LOAD_DYLIB for '{install_name}'.")
        elif cmd == LC_RPATH:
            stroff = struct.unpack("<I", buf[off + 8 : off + 12])[0]
            rp = buf[off + stroff : off + cmdsize].split(b"\x00", 1)[0].decode("ascii", errors="ignore")
            if rp == "@executable_path/Frameworks":
                has_rpath_frameworks = True
        elif cmd == LC_CODE_SIGNATURE:
            codesig_cmd_idx = idx
            codesig_cmd_off = off
            codesig_cmd_size = cmdsize
            codesig_data_off, codesig_data_size = struct.unpack("<II", buf[off + 8 : off + 16])
        off += cmdsize

    if not has_rpath_frameworks:
        raise ValueError("Expected LC_RPATH '@executable_path/Frameworks' not found in main binary.")

    # 1. Strip stale LC_CODE_SIGNATURE if it is at EOF (standard Apple layout)
    if codesig_cmd_off is not None:
        if codesig_data_off + codesig_data_size == len(buf) and linkedit_cmd_off is not None:
            # Remove LC_CODE_SIGNATURE load command by shifting any subsequent load commands left
            tail_start = codesig_cmd_off + codesig_cmd_size
            tail_len = cmds_end - tail_start
            if tail_len > 0:
                buf[codesig_cmd_off : codesig_cmd_off + tail_len] = buf[tail_start:cmds_end]
            cmds_end -= codesig_cmd_size
            buf[cmds_end : cmds_end + codesig_cmd_size] = b"\x00" * codesig_cmd_size
            ncmds -= 1
            sizeofcmds -= codesig_cmd_size

            # Trim signature blob and update __LINKEDIT filesize/vmsize
            del buf[codesig_data_off:]
            new_linkedit_fsz = codesig_data_off - linkedit_foff
            new_linkedit_vmsz = align_up(new_linkedit_fsz, 0x4000)
            struct.pack_into("<Q", buf, linkedit_cmd_off + 32, new_linkedit_vmsz)
            struct.pack_into("<Q", buf, linkedit_cmd_off + 48, new_linkedit_fsz)
            print(
                f"[inject] Stripped LC_CODE_SIGNATURE (idx={codesig_cmd_idx}, trimmed {codesig_data_size} bytes; "
                f"__LINKEDIT filesize={hex(new_linkedit_fsz)}, vmsize={hex(new_linkedit_vmsz)})"
            )
        else:
            print("[inject] Note: LC_CODE_SIGNATURE is not at EOF; leaving blob in place.")

    # 2. Build LC_LOAD_DYLIB command
    name_bytes = install_name.encode("ascii") + b"\x00"
    dylib_cmdsize = align_up(24 + len(name_bytes), 8)
    load_dylib_cmd = struct.pack("<IIIIII", LC_LOAD_DYLIB, dylib_cmdsize, 24, 2, 0x00010000, 0x00010000)
    load_dylib_cmd += name_bytes.ljust(dylib_cmdsize - 24, b"\x00")

    free_header_bytes = first_section_foff - cmds_end
    if free_header_bytes < dylib_cmdsize:
        raise ValueError(
            f"Not enough free header padding ({free_header_bytes} bytes) for LC_LOAD_DYLIB ({dylib_cmdsize} bytes)."
        )

    # Verify the target header slot is zero-padded
    if any(b != 0 for b in buf[cmds_end : cmds_end + dylib_cmdsize]):
        raise ValueError("Target header padding region is not zeroed; aborting safely.")

    buf[cmds_end : cmds_end + dylib_cmdsize] = load_dylib_cmd
    ncmds += 1
    sizeofcmds += dylib_cmdsize

    struct.pack_into("<II", buf, 16, ncmds, sizeofcmds)
    verify_patched_macho(bytes(buf), install_name)
    print(
        f"[inject] Appended LC_LOAD_DYLIB '{install_name}' ({dylib_cmdsize} bytes; "
        f"remaining header padding={first_section_foff - (32 + sizeofcmds)} bytes)"
    )
    return bytes(buf)


def verify_patched_macho(data: bytes, expected_dylib: str) -> None:
    magic, _cpu, _sub, _ft, ncmds, sizeofcmds, _fl, _res = struct.unpack("<IIIIIIII", data[:32])
    assert magic == MH_MAGIC_64
    off = 32
    found = False
    for _ in range(ncmds):
        cmd, cmdsize = struct.unpack("<II", data[off : off + 8])
        assert cmdsize >= 8 and cmdsize % 8 == 0, f"Invalid cmdsize {cmdsize} at {hex(off)}"
        if cmd == LC_LOAD_DYLIB:
            stroff = struct.unpack("<I", data[off + 8 : off + 12])[0]
            name = data[off + stroff : off + cmdsize].split(b"\x00", 1)[0].decode("ascii", errors="ignore")
            if name == expected_dylib:
                found = True
        elif cmd == LC_SEGMENT_64:
            segname = data[off + 8 : off + 24].rstrip(b"\x00").decode("ascii", errors="ignore")
            _vm, _vmsz, foff, fsz = struct.unpack("<QQQQ", data[off + 24 : off + 56])
            if segname == "__LINKEDIT":
                assert foff + fsz == len(data), f"__LINKEDIT end {hex(foff+fsz)} != len {hex(len(data))}"
        off += cmdsize
    assert off == 32 + sizeofcmds, f"Load command walk mismatch: {hex(off)} != {hex(32 + sizeofcmds)}"
    assert found, f"Verification failed: '{expected_dylib}' not found in patched Mach-O."


def patch_info_plist(raw_plist: bytes, bundle_id: str | None, display_name: str | None) -> bytes:
    pl = plistlib.loads(raw_plist)
    pl["UIFileSharingEnabled"] = True
    pl["LSSupportsOpeningDocumentsInPlace"] = True
    if bundle_id:
        pl["CFBundleIdentifier"] = bundle_id
    if display_name:
        pl["CFBundleDisplayName"] = display_name
    return plistlib.dumps(pl, fmt=plistlib.FMT_BINARY)


def inject_ipa(
    input_ipa: str,
    dylib_path: str,
    output_ipa: str,
    bundle_id: str | None = None,
    display_name: str | None = None,
    adhoc_sign: bool = False,
) -> None:
    if os.path.abspath(input_ipa) == os.path.abspath(output_ipa):
        raise ValueError("Output IPA path must be different from input IPA path.")

    with open(dylib_path, "rb") as f:
        dylib_bytes = f.read()
    validate_dylib(dylib_bytes)
    print(f"[inject] Validated ARM64 dylib ({len(dylib_bytes)} bytes): {dylib_path}")

    if adhoc_sign:
        # On macOS, extract -> patch -> ad-hoc codesign -> zip so TrollStore / local tools accept it directly
        with tempfile.TemporaryDirectory(prefix="arc_ipa_inject_") as tmp:
            with zipfile.ZipFile(input_ipa, "r") as zin:
                zin.extractall(tmp)
            app_dir = os.path.join(tmp, "Payload", "Arc-mobile.app")
            main_bin = os.path.join(app_dir, "Arc-mobile")
            with open(main_bin, "rb") as f:
                patched_bin = patch_macho_add_dylib(f.read())
            with open(main_bin, "wb") as f:
                f.write(patched_bin)
            os.chmod(main_bin, 0o755)

            fw_dir = os.path.join(app_dir, "Frameworks")
            os.makedirs(fw_dir, exist_ok=True)
            dst_dylib = os.path.join(fw_dir, "ArcPracticePlugin.dylib")
            with open(dst_dylib, "wb") as f:
                f.write(dylib_bytes)
            os.chmod(dst_dylib, 0o755)

            plist_path = os.path.join(app_dir, "Info.plist")
            with open(plist_path, "rb") as f:
                patched_plist = patch_info_plist(f.read(), bundle_id, display_name)
            with open(plist_path, "wb") as f:
                f.write(patched_plist)

            codesig_dir = os.path.join(app_dir, "_CodeSignature")
            if os.path.isdir(codesig_dir):
                shutil.rmtree(codesig_dir)

            subprocess.run(["codesign", "--force", "--sign", "-", dst_dylib], check=True)
            subprocess.run(["codesign", "--force", "--sign", "-", app_dir], check=True)

            os.makedirs(os.path.dirname(os.path.abspath(output_ipa)), exist_ok=True)
            with zipfile.ZipFile(output_ipa, "w", compression=zipfile.ZIP_DEFLATED) as zout:
                for root, _dirs, files in os.walk(os.path.join(tmp, "Payload")):
                    for name in files:
                        full = os.path.join(root, name)
                        rel = os.path.relpath(full, tmp).replace("\\", "/")
                        zout.write(full, rel)
    else:
        os.makedirs(os.path.dirname(os.path.abspath(output_ipa)), exist_ok=True)
        with zipfile.ZipFile(input_ipa, "r") as zin, zipfile.ZipFile(
            output_ipa, "w", compression=zipfile.ZIP_DEFLATED
        ) as zout:
            for item in zin.infolist():
                name = item.filename
                # Skip stale app code signature & embedded provisioning profile so sideloaders re-sign cleanly
                if name.startswith(APP_BUNDLE_PREFIX + "_CodeSignature/") or name == APP_BUNDLE_PREFIX + "embedded.mobileprovision":
                    continue

                if name == MAIN_BIN_REL:
                    patched_bin = patch_macho_add_dylib(zin.read(name))
                    zi = zipfile.ZipInfo(name, date_time=item.date_time)
                    zi.external_attr = item.external_attr or (0o100755 << 16)
                    zi.compress_type = zipfile.ZIP_DEFLATED
                    zout.writestr(zi, patched_bin)
                elif name == INFO_PLIST_REL:
                    patched_plist = patch_info_plist(zin.read(name), bundle_id, display_name)
                    zi = zipfile.ZipInfo(name, date_time=item.date_time)
                    zi.external_attr = item.external_attr
                    zi.compress_type = zipfile.ZIP_DEFLATED
                    zout.writestr(zi, patched_plist)
                else:
                    # Copy unchanged assets preserving compression type & permissions
                    zi = zipfile.ZipInfo(name, date_time=item.date_time)
                    zi.external_attr = item.external_attr
                    zi.compress_type = item.compress_type
                    zout.writestr(zi, zin.read(name))

            # Add our injected ARM64 dylib into Frameworks/
            dzi = zipfile.ZipInfo(DYLIB_REL)
            dzi.external_attr = 0o100755 << 16
            dzi.compress_type = zipfile.ZIP_DEFLATED
            zout.writestr(dzi, dylib_bytes)

    print(f"[inject] Wrote patched IPA: {output_ipa} ({os.path.getsize(output_ipa)} bytes)")


def main() -> int:
    parser = argparse.ArgumentParser(description="Inject ArcPracticePlugin.dylib into original.ipa (Arcaea iOS 6.0.0).")
    parser.add_argument("input_ipa", help="Path to original.ipa")
    parser.add_argument("dylib", help="Path to compiled ARM64 ArcPracticePlugin.dylib")
    parser.add_argument("output_ipa", help="Output path for the patched .ipa")
    parser.add_argument("--bundle-id", default=None, help="Optional replacement CFBundleIdentifier (e.g. moe.practice.arc)")
    parser.add_argument("--display-name", default=None, help="Optional replacement CFBundleDisplayName (e.g. ArcPractice)")
    parser.add_argument("--adhoc-sign", action="store_true", help="macOS only: ad-hoc codesign before zipping")
    args = parser.parse_args()

    inject_ipa(
        input_ipa=args.input_ipa,
        dylib_path=args.dylib,
        output_ipa=args.output_ipa,
        bundle_id=args.bundle_id,
        display_name=args.display_name,
        adhoc_sign=args.adhoc_sign,
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
