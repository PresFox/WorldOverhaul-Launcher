"""Validate literal C3D export references without loading DLLs or opening windows."""
import argparse
from pathlib import Path
import re
import struct

def exports(path):
    data = path.read_bytes()
    u16 = lambda o: struct.unpack_from("<H", data, o)[0]
    u32 = lambda o: struct.unpack_from("<I", data, o)[0]
    pe = u32(0x3c)
    assert data[pe:pe+4] == b"PE\0\0"
    optional = pe + 24
    assert u16(optional) == 0x20b, "Expected x64 PE"
    sections = optional + u16(pe+20)
    def offset(rva):
        for i in range(u16(pe+6)):
            s = sections + i*40
            if u32(s+12) <= rva < u32(s+12)+max(u32(s+8),u32(s+16)):
                return rva-u32(s+12)+u32(s+20)
        raise ValueError(f"Unmapped RVA {rva:x}")
    directory = offset(u32(optional+112))
    names = offset(u32(directory+32))
    result = set()
    for i in range(u32(directory+24)):
        start = offset(u32(names+i*4))
        result.add(data[start:data.index(b"\0",start)].decode("ascii"))
    return result

if __name__ == "__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("dll",type=Path)
    args=parser.parse_args()
    symbols=exports(args.dll)
    source=Path(__file__).resolve().parents[1]
    required=set()
    for file in source.glob("*.cpp"):
        required.update(re.findall(r'"(\?[^"\s]+Z)"',file.read_text()))
    required.discard("??3@YAXPEAX@Z")  # Explicitly resolved from msvcr110.dll, not C3D.
    missing=required-symbols
    assert not missing, "Missing exports: " + repr(sorted(missing))
    print(f"PASS: {len(required)} native export references present; no DLL loaded")
