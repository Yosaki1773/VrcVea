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
import hashlib
import math
import os
import plistlib
import shutil
import struct
import subprocess
import sys
import tempfile
import zipfile

MH_MAGIC_64 = 0xFEEDFACF
MH_EXECUTE = 0x2
MH_DYLIB = 0x6
LC_LOAD_DYLIB = 0x0000000C
LC_ID_DYLIB = 0x0000000D
LC_SEGMENT_64 = 0x00000019
LC_CODE_SIGNATURE = 0x0000001D
LC_RPATH = 0x8000001C

CSMAGIC_EMBEDDED_SIGNATURE = 0xFADE0CC0
CSMAGIC_CODEDIRECTORY = 0xFADE0C02
CSMAGIC_EMBEDDED_ENTITLEMENTS = 0xFADE7171
CSMAGIC_EMBEDDED_DER_ENTITLEMENTS = 0xFADE7172
CSSLOT_CODEDIRECTORY = 0
CSSLOT_INFOSLOT = 1
CSSLOT_ENTITLEMENTS = 5
CSSLOT_ENTITLEMENTS_DER = 7
CS_ADHOC = 0x00000002
CS_HASHTYPE_SHA256 = 2
CS_SHA256_LEN = 32
CS_PAGE_SIZE = 4096
CS_PAGE_SHIFT = 12
CS_EXECSEG_MAIN_BINARY = 0x1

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


def strip_codesign_macho(raw: bytes) -> bytes:
    """Strips an existing trailing LC_CODE_SIGNATURE blob and updates __LINKEDIT."""
    buf = bytearray(raw)
    magic, _cpu, _sub, _ft, ncmds, sizeofcmds, _fl, _res = struct.unpack("<IIIIIIII", buf[:32])
    if magic != MH_MAGIC_64:
        return raw

    off = 32
    cmds_end = 32 + sizeofcmds
    linkedit_cmd_off = None
    linkedit_foff = None
    cs_off = cs_sz = cs_do = cs_ds = None

    for _ in range(ncmds):
        cmd, cmdsize = struct.unpack("<II", buf[off : off + 8])
        if cmd == LC_SEGMENT_64:
            seg = buf[off + 8 : off + 24].rstrip(b"\x00").decode("ascii", errors="ignore")
            if seg == "__LINKEDIT":
                linkedit_cmd_off = off
                linkedit_foff = struct.unpack("<Q", buf[off + 40 : off + 48])[0]
        elif cmd == LC_CODE_SIGNATURE:
            cs_off = off
            cs_sz = cmdsize
            cs_do, cs_ds = struct.unpack("<II", buf[off + 8 : off + 16])
        off += cmdsize

    if cs_off is None or linkedit_cmd_off is None or cs_do + cs_ds != len(buf):
        return raw

    tail_start = cs_off + cs_sz
    tail_len = cmds_end - tail_start
    if tail_len > 0:
        buf[cs_off : cs_off + tail_len] = buf[tail_start:cmds_end]
    cmds_end -= cs_sz
    buf[cmds_end : cmds_end + cs_sz] = b"\x00" * cs_sz
    ncmds -= 1
    sizeofcmds -= cs_sz

    del buf[cs_do:]
    new_fsz = cs_do - linkedit_foff
    new_vmsz = align_up(new_fsz, 0x4000)
    struct.pack_into("<Q", buf, linkedit_cmd_off + 32, new_vmsz)
    struct.pack_into("<Q", buf, linkedit_cmd_off + 48, new_fsz)
    struct.pack_into("<II", buf, 16, ncmds, sizeofcmds)
    return bytes(buf)


def extract_entitlements_blobs(raw: bytes) -> dict[int, bytes]:
    """Extracts existing XML (slot 5) and DER (slot 7) entitlement blobs from LC_CODE_SIGNATURE."""
    out: dict[int, bytes] = {}
    if len(raw) < 32:
        return out
    magic, _cpu, _sub, _ft, ncmds, _sz, _fl, _res = struct.unpack("<IIIIIIII", raw[:32])
    if magic != MH_MAGIC_64:
        return out
    off = 32
    for _ in range(ncmds):
        cmd, cmdsize = struct.unpack("<II", raw[off : off + 8])
        if cmd == LC_CODE_SIGNATURE:
            do, ds = struct.unpack("<II", raw[off + 8 : off + 16])
            blob = raw[do : do + ds]
            if len(blob) >= 12:
                smagic, _slen, count = struct.unpack(">III", blob[:12])
                if smagic == CSMAGIC_EMBEDDED_SIGNATURE:
                    for i in range(count):
                        btype, boff = struct.unpack(">II", blob[12 + i * 8 : 20 + i * 8])
                        if btype in (CSSLOT_ENTITLEMENTS, CSSLOT_ENTITLEMENTS_DER) and boff + 8 <= len(blob):
                            bmagic, blen = struct.unpack(">II", blob[boff : boff + 8])
                            if bmagic in (CSMAGIC_EMBEDDED_ENTITLEMENTS, CSMAGIC_EMBEDDED_DER_ENTITLEMENTS):
                                out[btype] = blob[boff : boff + blen]
            break
        off += cmdsize
    return out


def adhoc_sign_macho(
    raw: bytes,
    identifier: str,
    entitlement_blobs: dict[int, bytes] | None = None,
    info_plist_bytes: bytes | None = None,
) -> bytes:
    """
    Pure-Python Apple-spec ad-hoc Mach-O code signer (CS_CodeDirectory v0x20400, SHA-256 4KB pages, CS_ADHOC).
    Preserves optional XML/DER entitlement blobs (slots 5 & 7) and Info.plist hash (slot 1) so TrollStore /
    iOS 15+ AMFI keeps the original app's sandbox, GameCenter, and Keychain entitlements intact.
    """
    buf = bytearray(strip_codesign_macho(raw))
    magic, cputype, _sub, filetype, ncmds, sizeofcmds, _fl, _res = struct.unpack("<IIIIIIII", buf[:32])
    if magic != MH_MAGIC_64 or cputype != 0x0100000C:
        raise ValueError("adhoc_sign_macho requires an ARM64 64-bit Mach-O binary.")

    off = 32
    cmds_end = 32 + sizeofcmds
    first_section_foff = len(buf)
    linkedit_cmd_off = None
    linkedit_foff = None
    text_foff = 0
    text_fsz = 0

    for _ in range(ncmds):
        cmd, cmdsize = struct.unpack("<II", buf[off : off + 8])
        if cmd == LC_SEGMENT_64:
            seg = buf[off + 8 : off + 24].rstrip(b"\x00").decode("ascii", errors="ignore")
            _vm, _vmsz, fo, fsz, _maxp, _initp, nsects, _sf = struct.unpack("<QQQQIIII", buf[off + 24 : off + 72])
            if seg == "__LINKEDIT":
                linkedit_cmd_off = off
                linkedit_foff = fo
            elif seg == "__TEXT":
                text_foff = fo
                text_fsz = fsz
            soff = off + 72
            for _ in range(nsects):
                _sn, _sg, _a, s_sz, s_fo = struct.unpack("<16s16sQQI", buf[soff : soff + 52])
                if s_sz > 0 and s_fo > 0 and s_fo < first_section_foff:
                    first_section_foff = s_fo
                soff += 80
        off += cmdsize

    if linkedit_cmd_off is None:
        raise ValueError("Missing __LINKEDIT segment; cannot embed LC_CODE_SIGNATURE.")
    if first_section_foff - cmds_end < 16:
        raise ValueError("Not enough free header padding for LC_CODE_SIGNATURE.")

    # Align code limit to 16 bytes before appending signature blob
    code_limit = align_up(len(buf), 16)
    if code_limit > len(buf):
        buf.extend(b"\x00" * (code_limit - len(buf)))

    extra_blobs: list[tuple[int, bytes]] = []
    if entitlement_blobs:
        for slot in sorted(entitlement_blobs.keys()):
            extra_blobs.append((slot, entitlement_blobs[slot]))

    n_special_slots = 0
    if extra_blobs:
        n_special_slots = max(slot for slot, _ in extra_blobs)
    elif info_plist_bytes is not None:
        n_special_slots = CSSLOT_INFOSLOT

    ident_bytes = identifier.encode("utf-8") + b"\x00"
    n_code_slots = math.ceil(code_limit / CS_PAGE_SIZE)
    cd_header_size = 88  # CS_CodeDirectory v0x20400
    ident_offset = cd_header_size
    special_hashes_offset = ident_offset + len(ident_bytes)
    hash_offset = special_hashes_offset + n_special_slots * CS_SHA256_LEN
    cd_length = hash_offset + n_code_slots * CS_SHA256_LEN

    blob_count = 1 + len(extra_blobs)
    super_header_size = 12 + 8 * blob_count
    super_length = super_header_size + cd_length + sum(len(b) for _, b in extra_blobs)
    sig_size_aligned = align_up(super_length, 16)

    # Write LC_CODE_SIGNATURE & update __LINKEDIT BEFORE computing page hashes!
    buf[cmds_end : cmds_end + 16] = struct.pack("<IIII", LC_CODE_SIGNATURE, 16, code_limit, sig_size_aligned)
    ncmds += 1
    sizeofcmds += 16
    struct.pack_into("<II", buf, 16, ncmds, sizeofcmds)

    new_linkedit_fsz = (code_limit + sig_size_aligned) - linkedit_foff
    new_linkedit_vmsz = align_up(new_linkedit_fsz, 0x4000)
    struct.pack_into("<Q", buf, linkedit_cmd_off + 32, new_linkedit_vmsz)
    struct.pack_into("<Q", buf, linkedit_cmd_off + 48, new_linkedit_fsz)

    # Build special slot hashes in reverse order: slot -n_special_slots .. slot -1
    special_hashes = bytearray()
    blob_map = dict(extra_blobs)
    for slot in range(n_special_slots, 0, -1):
        if slot == CSSLOT_INFOSLOT and info_plist_bytes is not None:
            special_hashes.extend(hashlib.sha256(info_plist_bytes).digest())
        elif slot in blob_map:
            special_hashes.extend(hashlib.sha256(blob_map[slot]).digest())
        else:
            special_hashes.extend(b"\x00" * CS_SHA256_LEN)

    # Compute SHA-256 digests over every 4KB page up to code_limit
    hashes = bytearray()
    for page_start in range(0, code_limit, CS_PAGE_SIZE):
        page_end = min(page_start + CS_PAGE_SIZE, code_limit)
        hashes.extend(hashlib.sha256(buf[page_start:page_end]).digest())

    exec_seg_flags = CS_EXECSEG_MAIN_BINARY if filetype == MH_EXECUTE else 0
    cd_header = struct.pack(
        ">IIIIIIIIIBBBBIIIIQQQQ",
        CSMAGIC_CODEDIRECTORY,
        cd_length,
        0x00020400,
        CS_ADHOC,
        hash_offset,
        ident_offset,
        n_special_slots,
        n_code_slots,
        code_limit,
        CS_SHA256_LEN,
        CS_HASHTYPE_SHA256,
        0,  # platform
        CS_PAGE_SHIFT,
        0,  # spare2
        0,  # scatterOffset
        0,  # teamOffset
        0,  # spare3
        0,  # codeLimit64
        text_foff,
        text_fsz,
        exec_seg_flags,
    )
    assert len(cd_header) == cd_header_size
    cd_blob = cd_header + ident_bytes + special_hashes + hashes
    assert len(cd_blob) == cd_length

    all_blobs = [(CSSLOT_CODEDIRECTORY, cd_blob)] + extra_blobs
    index_bytes = bytearray()
    payload_bytes = bytearray()
    cur_off = super_header_size
    for btype, bdata in all_blobs:
        index_bytes.extend(struct.pack(">II", btype, cur_off))
        payload_bytes.extend(bdata)
        cur_off += len(bdata)

    super_blob = struct.pack(">III", CSMAGIC_EMBEDDED_SIGNATURE, super_length, blob_count) + index_bytes + payload_bytes
    if len(super_blob) < sig_size_aligned:
        super_blob += b"\x00" * (sig_size_aligned - len(super_blob))

    buf.extend(super_blob)
    verify_adhoc_signature(bytes(buf), info_plist_bytes=info_plist_bytes)
    print(
        f"[sign] Ad-hoc signed '{identifier}' (pages={n_code_slots}, specialSlots={n_special_slots}, "
        f"entitlementBlobs={len(extra_blobs)}, codeLimit={hex(code_limit)}, sig={sig_size_aligned} bytes)"
    )
    return bytes(buf)


def verify_adhoc_signature(data: bytes, info_plist_bytes: bytes | None = None) -> None:
    ncmds = struct.unpack("<I", data[16:20])[0]
    off = 32
    cs_do = cs_ds = None
    for _ in range(ncmds):
        cmd, sz = struct.unpack("<II", data[off : off + 8])
        if cmd == LC_CODE_SIGNATURE:
            cs_do, cs_ds = struct.unpack("<II", data[off + 8 : off + 16])
        off += sz
    assert cs_do is not None and cs_do + cs_ds == len(data), "Missing or misaligned LC_CODE_SIGNATURE"
    blob = data[cs_do : cs_do + cs_ds]
    smagic, _slen, count = struct.unpack(">III", blob[:12])
    assert smagic == CSMAGIC_EMBEDDED_SIGNATURE and count >= 1

    blobs: dict[int, bytes] = {}
    cd_off = None
    for i in range(count):
        btype, boff = struct.unpack(">II", blob[12 + i * 8 : 20 + i * 8])
        _bm, blen = struct.unpack(">II", blob[boff : boff + 8])
        blobs[btype] = blob[boff : boff + blen]
        if btype == CSSLOT_CODEDIRECTORY:
            cd_off = boff
    assert cd_off is not None, "Missing CSSLOT_CODEDIRECTORY"

    cdmagic, _cdlen, ver, fl, hoff, _ioff, nspec, ncode, cl, hsz, htype, _p, psh, _s2 = struct.unpack(
        ">IIIIIIIIIBBBBI", blob[cd_off : cd_off + 44]
    )
    assert cdmagic == CSMAGIC_CODEDIRECTORY and ver == 0x20400 and fl == CS_ADHOC
    assert cl == cs_do and hsz == 32 and htype == 2 and (1 << psh) == 4096

    # Verify every populated special slot hash (Info.plist, Entitlements XML, Entitlements DER)
    for slot in range(1, nspec + 1):
        slot_hash = blob[cd_off + hoff - slot * 32 : cd_off + hoff - (slot - 1) * 32]
        if slot == CSSLOT_INFOSLOT and info_plist_bytes is not None:
            assert slot_hash == hashlib.sha256(info_plist_bytes).digest(), "Info.plist slot -1 hash mismatch!"
        elif slot in blobs:
            assert slot_hash == hashlib.sha256(blobs[slot]).digest(), f"Special slot -{slot} hash mismatch!"

    # Spot-check page 0 and final page hashes
    p0_expected = hashlib.sha256(data[0 : min(4096, cl)]).digest()
    assert blob[cd_off + hoff : cd_off + hoff + 32] == p0_expected, "Page 0 SHA-256 mismatch!"
    last_start = (ncode - 1) * 4096
    plast_expected = hashlib.sha256(data[last_start:cl]).digest()
    last_off = cd_off + hoff + (ncode - 1) * 32
    assert blob[last_off : last_off + 32] == plast_expected, "Final page SHA-256 mismatch!"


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
                    orig_main = zin.read(name)
                    orig_entitlements = extract_entitlements_blobs(orig_main)
                    patched_plist_for_hash = patch_info_plist(zin.read(INFO_PLIST_REL), bundle_id, display_name)
                    patched_bin = patch_macho_add_dylib(orig_main)
                    eff_bid = bundle_id or plistlib.loads(zin.read(INFO_PLIST_REL)).get("CFBundleIdentifier", "moe.low.arc")
                    patched_bin = adhoc_sign_macho(
                        patched_bin,
                        eff_bid,
                        entitlement_blobs=orig_entitlements,
                        info_plist_bytes=patched_plist_for_hash,
                    )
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

            # Ad-hoc sign and add our injected ARM64 dylib into Frameworks/
            signed_dylib = adhoc_sign_macho(dylib_bytes, "ArcPracticePlugin")
            dzi = zipfile.ZipInfo(DYLIB_REL)
            dzi.external_attr = 0o100755 << 16
            dzi.compress_type = zipfile.ZIP_DEFLATED
            zout.writestr(dzi, signed_dylib)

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
