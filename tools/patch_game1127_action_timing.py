#!/usr/bin/env python3
"""Patch the supported game1127.dll to append Blackthorn action timestamps."""

from __future__ import annotations

import hashlib
import shutil
import struct
import sys
from pathlib import Path

from keystone import KS_ARCH_X86, KS_MODE_32, Ks


EXPECTED_SHA256 = "c62ecceb3edfe09c455a3f38d9ed3d0bda6120f6098e5ad0e23c7f36a5790ff3"
PATCHED_MARKER = b"BTAT1\0"

IMAGE_BASE = 0x00400000
TEXT_RAW_OFFSET = 0x1000
TEXT_RVA = 0x1000

PACKET_BUILDER_VA = 0x0042828E
GET_TICK_COUNT_IAT_VA = 0x0079C1A0
CODE_CAVE_VA = 0x0079BB00

# Calls to the packet builder for UseSpell, UseSkill, and CommandHandler.
CALL_SITES = {
    "UseSpell": 0x0042B679,
    "UseSkill": 0x0042B79A,
    "CommandHandler": 0x0042BD8C,
}


def va_to_offset(va: int) -> int:
    return TEXT_RAW_OFFSET + (va - IMAGE_BASE - TEXT_RVA)


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def call_bytes(source_va: int, target_va: int) -> bytes:
    return b"\xE8" + struct.pack("<i", target_va - (source_va + 5))


def assemble_wrapper() -> bytes:
    # Signature is identical to the original cdecl builder:
    #   builder(payload, packetId, payloadLength, parameter)
    # The largest hooked payload is a 252-byte command, so 0x110 bytes is ample.
    source = f"""
        push ebp
        mov ebp, esp
        sub esp, 0x110
        push esi
        push edi
        push ecx
        mov esi, dword ptr [ebp + 8]
        lea edi, [ebp - 0x110]
        mov ecx, dword ptr [ebp + 0x10]
        rep movsb
        mov word ptr [edi], 0x5442
        call dword ptr [{GET_TICK_COUNT_IAT_VA:#x}]
        mov dword ptr [edi + 2], eax
        push dword ptr [ebp + 0x14]
        mov eax, dword ptr [ebp + 0x10]
        add eax, 6
        push eax
        push dword ptr [ebp + 0x0c]
        lea eax, [ebp - 0x110]
        push eax
        call {PACKET_BUILDER_VA:#x}
        add esp, 0x10
        pop ecx
        pop edi
        pop esi
        leave
        ret
    """
    wrapper_va = CODE_CAVE_VA + len(PATCHED_MARKER)
    encoded, _ = Ks(KS_ARCH_X86, KS_MODE_32).asm(source, addr=wrapper_va)
    return bytes(encoded)


def patch(path: Path) -> None:
    original = path.read_bytes()
    original_hash = sha256(original)
    wrapper = assemble_wrapper()
    cave_offset = va_to_offset(CODE_CAVE_VA)

    if original[cave_offset : cave_offset + len(PATCHED_MARKER)] == PATCHED_MARKER:
        print(f"Already patched: {path}")
        return

    if original_hash != EXPECTED_SHA256:
        raise RuntimeError(
            f"Unsupported DLL hash {original_hash}; expected {EXPECTED_SHA256}. "
            "No changes were made."
        )

    expected_call = {
        name: call_bytes(site, PACKET_BUILDER_VA) for name, site in CALL_SITES.items()
    }
    for name, site in CALL_SITES.items():
        offset = va_to_offset(site)
        actual = original[offset : offset + 5]
        if actual != expected_call[name]:
            raise RuntimeError(
                f"{name} call-site mismatch at {site:#x}: {actual.hex()}. No changes were made."
            )

    cave_length = len(PATCHED_MARKER) + len(wrapper)
    if any(original[cave_offset : cave_offset + cave_length]):
        raise RuntimeError("The selected executable code cave is not empty. No changes were made.")

    backup = path.with_name(path.name + ".pre-action-timing.bak")
    if backup.exists():
        if sha256(backup.read_bytes()) != EXPECTED_SHA256:
            raise RuntimeError(f"Existing backup is not the supported original: {backup}")
    else:
        shutil.copy2(path, backup)

    patched = bytearray(original)
    patched[cave_offset : cave_offset + len(PATCHED_MARKER)] = PATCHED_MARKER
    wrapper_va = CODE_CAVE_VA + len(PATCHED_MARKER)
    wrapper_offset = cave_offset + len(PATCHED_MARKER)
    patched[wrapper_offset : wrapper_offset + len(wrapper)] = wrapper

    for site in CALL_SITES.values():
        offset = va_to_offset(site)
        patched[offset : offset + 5] = call_bytes(site, wrapper_va)

    path.write_bytes(patched)
    verify = path.read_bytes()
    if verify != patched:
        raise RuntimeError("Post-write verification failed")

    print(f"Patched: {path}")
    print(f"Backup:  {backup}")
    print(f"SHA256:  {sha256(verify)}")
    print(f"Wrapper: {wrapper_va:#010x} ({len(wrapper)} bytes)")
    for name, site in CALL_SITES.items():
        print(f"{name}: {site:#010x} -> {wrapper_va:#010x}")


if __name__ == "__main__":
    target = Path(sys.argv[1] if len(sys.argv) > 1 else r"C:\games\btnew\game1127.dll")
    patch(target)
