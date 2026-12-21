"""Loopback interoperability test for Check.exe. Never print the session PIN."""
import binascii
import plistlib
import socket
import sys
from itertools import count

from pyatv.protocols.airplay.srp import LegacySRPAuthHandler, new_credentials


def check(port, pin, wrong):
    with socket.create_connection(("127.0.0.1", port), timeout=4) as conn, conn.makefile("rb") as stream:
        sequence = count(1)

        def post(path, body=b"", expected=200):
            mime = "application/octet-stream"
            if isinstance(body, dict):
                mime = "application/x-apple-binary-plist"
                body = plistlib.dumps(body, fmt=plistlib.FMT_BINARY)
            header = (
                f"POST /{path} RTSP/1.0\r\nCSeq: {next(sequence)}\r\n"
                f"User-Agent: AirPlay/320.20\r\nContent-Type: {mime}\r\n"
                f"Content-Length: {len(body)}\r\n\r\n"
            )
            conn.sendall(header.encode("ascii") + body)
            status = stream.readline().split()
            if len(status) < 2 or int(status[1]) != expected:
                raise RuntimeError(f"{path} expected {expected}, received {status[:2]}")
            size = 0
            while line := stream.readline().strip():
                if line.lower().startswith(b"content-length:"):
                    size = int(line.split(b":")[1])
            return stream.read(size)

        client = LegacySRPAuthHandler(new_credentials())
        client.initialize()
        user = "02:00:00:00:00:01"
        different_pin = "1000" if pin != "1000" else "1001"
        client.step1(user, different_pin if wrong else pin)
        post("pair-pin-start")
        start = plistlib.loads(post("pair-setup-pin", {"method": "pin", "user": user}))
        pk, proof = map(binascii.unhexlify, client.step2(start["pk"], start["salt"]))
        reply = post("pair-setup-pin", {"pk": pk, "proof": proof}, 470 if wrong else 200)
        if wrong:
            return
        if not client.session.verify_proof(plistlib.loads(reply)["proof"].hex().encode()):
            raise ValueError("Server proof mismatch")
        epk, tag = client.step3()
        setup = plistlib.loads(post("pair-setup-pin", {"epk": epk, "authTag": tag}))
        if len(setup["epk"]) != 32 or len(setup["authTag"]) != 16:
            raise ValueError("Incomplete pair setup")
        response = post("pair-verify", client.verify1())
        if len(response) != 96:
            raise ValueError("Incomplete pair verification")
        post("pair-verify", client.verify2(response[:32], response[32:]))


if __name__ == "__main__":
    port, pin = input().split()
    check(int(port), pin, sys.argv[1] == "wrong")
