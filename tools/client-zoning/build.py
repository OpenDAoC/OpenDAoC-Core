"""Rebuild the zoning payload from the pinned libdeflate release source."""
import argparse
from hashlib import file_digest
from pathlib import Path
import subprocess
import tarfile
from tempfile import TemporaryDirectory

from generate import HERE, generate, write_outputs

VERSION = "1.26"
SOURCE_SHA256 = "125856d4656e0feab660f94842f835923410c9281fedbcee64598c918da42b5a"


def run(*args, cwd):
    subprocess.run(args, cwd=cwd, check=True)


def build(archive):
    with archive.open("rb") as source:
        if file_digest(source, "sha256").hexdigest() != SOURCE_SHA256:
            raise ValueError("Unexpected libdeflate release source SHA-256")
    with TemporaryDirectory() as directory:
        path = Path(directory)
        with tarfile.open(archive) as source:
            source.extractall(path, filter="data")
        source = path / f"libdeflate-{VERSION}"
        output = path / "build"
        run("cmake", "-S", source, "-B", output, "-G", "Visual Studio 17 2022", "-A", "Win32",
            "-DLIBDEFLATE_BUILD_GZIP=OFF", "-DLIBDEFLATE_GZIP_SUPPORT=OFF",
            "-DLIBDEFLATE_COMPRESSION_SUPPORT=OFF", "-DLIBDEFLATE_BUILD_SHARED_LIB=OFF",
            "-DCMAKE_C_FLAGS_RELEASE=/O2 /GS- /Zl /DNDEBUG", cwd=path)
        run("cmake", "--build", output, "--config", "Release", "--parallel", cwd=path)

        obj = path / "decoder.obj"
        decoder = path / "decoder.dll"
        run("cl", "/nologo", "/c", "/O2", "/GS-", "/Zl", "/DNDEBUG", "/std:c17",
            f"/I{source}", f"/Fo{obj}", HERE / "decoder.c", cwd=path)
        run("link", "/nologo", "/dll", "/noentry", "/nodefaultlib", "/machine:x86",
            "/dynamicbase", "/base:0x10000000", "/Brepro", "/opt:ref", "/opt:icf", f"/out:{decoder}",
            obj, output / "Release" / "deflatestatic.lib", cwd=path)
        write_outputs(generate(decoder))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    build(parser.parse_args().archive)
