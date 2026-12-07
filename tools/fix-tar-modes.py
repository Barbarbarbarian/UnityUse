# -*- coding: utf-8 -*-
"""Normalize unix modes inside release .tar.gz archives.

Windows NTFS carries no unix permission bits, so bsdtar on the publish host
writes every entry with the mode Windows reports (dirs 0777, files 0666).
Extracting on Linux/macOS then yields non-executable binaries.

Policy (applied to every member):
  directories                 -> 0755
  release executables (below) -> 0755
  all other regular files     -> 0644
Everything is rewritten member-by-member (streaming, low memory) and the
original archive is replaced atomically afterwards.

Usage: python tools/fix-tar-modes.py <archive.tar.gz>
"""
import io
import os
import sys
import tarfile

EXECUTABLES = {
    "unity-use/bin/UnityUse",
    "unity_use_mcp/UnityMcpServer",
}


def main():
    src = sys.argv[1]
    dst = src + ".modes.tmp"
    with tarfile.open(src, "r:gz") as tin, tarfile.open(dst, "w:gz") as tout:
        for m in tin:
            if m.isdir():
                m.mode = 0o755
                tout.addfile(m)
            elif m.isfile():
                if m.name in EXECUTABLES:
                    m.mode = 0o755
                else:
                    m.mode = 0o644
                f = tin.extractfile(m)
                try:
                    tout.addfile(m, f)
                finally:
                    f.close()
            else:
                m.mode = 0o755  # symlinks 等：可执行位无碍
                tout.addfile(m)
    os.replace(dst, src)
    print("modes normalized:", src)


if __name__ == "__main__":
    main()
