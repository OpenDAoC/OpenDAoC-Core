"""Verify and package prebuilt LoS caches with deployment-safe Unix permissions."""
import argparse
import hashlib
import json
from pathlib import Path
import struct
import tarfile


def digest_file(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").digest()


def verify(path, source_directory, source_hashes):
    size = path.stat().st_size
    if size < 64:
        raise ValueError(f"Truncated cache: {path.name}")
    with path.open("rb") as stream:
        header = stream.read(52)
        magic, version = struct.unpack_from("<QI", header)
        source_hash = header[12:44]
        if magic != 0x314853454D534F4C or version != 1:
            raise ValueError(f"Unsupported cache: {path.name}")
        source_name, separator, encoded_hash = path.name.rpartition(".v1.")
        if not separator or encoded_hash != source_hash.hex().upper() + ".bin":
            raise ValueError(f"Invalid cache identity: {path.name}")
        source = source_directory / source_name
        if source.is_symlink():
            raise ValueError(f"Cache source must be a regular asset file: {path.name}")
        if not source.is_file():
            return False
        if source_name not in source_hashes:
            source_hashes[source_name] = digest_file(source)
        if source_hashes[source_name] != source_hash:
            return False
        stream.seek(0)
        checksum = hashlib.sha256()
        remaining = size - 32
        while remaining:
            chunk = stream.read(min(remaining, 65536))
            if not chunk:
                raise ValueError(f"Truncated cache: {path.name}")
            checksum.update(chunk)
            remaining -= len(chunk)
        if checksum.digest() != stream.read(32):
            raise ValueError(f"Invalid cache checksum: {path.name}")
    return True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("collision_directory", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    assets = args.collision_directory.resolve(strict=True)
    cache = assets / ".los-cache"
    files = sorted(cache.glob("*.bin"))
    if not files or any(path.is_symlink() or not path.is_file() for path in files):
        raise ValueError("Expected regular prebuilt cache files under collision/.los-cache")
    source_hashes = {}
    current = [path for path in files if verify(path, assets, source_hashes)]
    stale = len(files) - len(current)
    files = current
    if not files:
        raise ValueError("No caches match the current source assets; prewarm with the server build first")
    output = args.output.resolve()
    with tarfile.open(output, "w:gz", compresslevel=1) as archive:
        directory = tarfile.TarInfo(".los-cache")
        directory.type = tarfile.DIRTYPE
        directory.mode = 0o755
        archive.addfile(directory)
        for path in files:
            info = archive.gettarinfo(str(path), arcname=".los-cache/" + path.name)
            info.mode = 0o644
            info.uid = info.gid = 0
            info.uname = info.gname = "root"
            with path.open("rb") as stream:
                archive.addfile(info, stream)
    print(json.dumps({"files": len(files), "skipped_stale_files": stale, "cache_bytes": sum(p.stat().st_size for p in files),
                      "archive_bytes": output.stat().st_size, "sha256": digest_file(output).hex(),
                      "output": str(output)}))


if __name__ == "__main__":
    main()
