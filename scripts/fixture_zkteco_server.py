#!/usr/bin/env python3
"""Controlled local ZKTeco TCP attendance fixture for process-level verification.

This fixture serves one 40-byte attendance record (<H24sB4sB8s) for an employee code
argument. It is not a physical device and does not implement vendor writes.
"""
import argparse
import datetime as dt
import socket
import struct
import time

TOP1 = 20560
TOP2 = 32130
SESSION = 0x1234


def encode_time(value: dt.datetime) -> int:
    days = ((value.year % 100) * 12 * 31 + (value.month - 1) * 31 + value.day - 1) * 86400
    return days + value.hour * 3600 + value.minute * 60 + value.second


def record40(code: str, when: dt.datetime, status: int, punch: int) -> bytes:
    data = bytearray(40)
    struct.pack_into("<H", data, 0, 1)
    encoded = code.encode("ascii")[:24]
    data[2:2 + len(encoded)] = encoded
    data[26] = status
    struct.pack_into("<I", data, 27, encode_time(when))
    data[31] = punch
    return bytes(data)


def response(command: int, reply: int, data: bytes) -> bytes:
    body = struct.pack("<HHHH", command, 0, SESSION, reply) + data
    return struct.pack("<HHI", TOP1, TOP2, len(body)) + body


def recv_exact(connection: socket.socket, size: int) -> bytes:
    data = b""
    while len(data) < size:
        part = connection.recv(size - len(data))
        if not part:
            raise ConnectionError("closed")
        data += part
    return data


def serve(listener: socket.socket, records: list[bytes]) -> None:
    total = sum(len(record) for record in records)
    buffer = struct.pack("<I", total) + b"".join(records)
    while True:
        connection, _ = listener.accept()
        with connection:
            try:
                while True:
                    top = recv_exact(connection, 8)
                    _, _, length = struct.unpack("<HHI", top)
                    body = recv_exact(connection, length)
                    command = struct.unpack_from("<H", body, 0)[0]
                    reply = struct.unpack_from("<H", body, 6)[0]
                    if command == 1000:
                        connection.sendall(response(2000, reply, b""))
                    elif command == 50:
                        sizes = bytearray(80)
                        struct.pack_into("<i", sizes, 32, len(records))
                        connection.sendall(response(2000, reply, bytes(sizes)))
                    elif command == 1503:
                        prepared = bytearray(5)
                        struct.pack_into("<I", prepared, 1, len(buffer))
                        connection.sendall(response(1500, reply, bytes(prepared)))
                    elif command == 1504:
                        connection.sendall(response(2002, reply, buffer))
                        connection.sendall(response(2000, reply, b""))
                    elif command in (1502, 1001):
                        connection.sendall(response(2000, reply, b""))
                        if command == 1001:
                            break
                    else:
                        connection.sendall(response(2001, reply, b""))
            except ConnectionError:
                pass


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=4370)
    parser.add_argument("--employee-code", default="FIX001")
    parser.add_argument("--punch-minutes-ago", type=int, default=5)
    parser.add_argument("--punch-type", type=int, default=3, help="0 password, 1 fingerprint, 2 card, 3 face")
    parser.add_argument("--records-file", help="optional file with lines: EMPLOYEE_CODE,MINUTES_AGO,PUNCH_TYPE,STATUS")
    parser.add_argument("--reference-now", help="optional fixed ISO local time so records keep identity across restarts")
    args = parser.parse_args()
    reference = dt.datetime.fromisoformat(args.reference_now) if args.reference_now else dt.datetime.now(dt.timezone.utc).replace(tzinfo=None)
    records = []
    if args.records_file:
        with open(args.records_file, encoding="utf-8") as source:
            for line in source:
                line = line.strip()
                if not line or line.startswith("#"):
                    continue
                parts = [part.strip() for part in line.split(",")]
                code = parts[0]
                minutes = int(parts[1]) if len(parts) > 1 and parts[1] else args.punch_minutes_ago
                punch = int(parts[2]) if len(parts) > 2 and parts[2] else args.punch_type
                status = int(parts[3]) if len(parts) > 3 and parts[3] else 0
                records.append(record40(code, reference - dt.timedelta(minutes=minutes), status, punch))
    else:
        when = reference - dt.timedelta(minutes=args.punch_minutes_ago)
        records = [record40(args.employee_code, when, status=0, punch=args.punch_type)]
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as listener:
        listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        listener.bind((args.host, args.port))
        listener.listen(8)
        print(
            f"ZKTeco fixture listening on {args.host}:{args.port} with {len(records)} record(s)",
            flush=True,
        )
        serve(listener, records)


if __name__ == "__main__":
    main()
