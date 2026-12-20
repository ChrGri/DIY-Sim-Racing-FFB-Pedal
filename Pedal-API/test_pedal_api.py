#!/usr/bin/env python3
"""
Standalone test client for the DIY Sim Racing FFB Pedal API:
  - HTTP JSON API (default http://127.0.0.1:8085): state, per-pedal config, config files, pipeline outputs
  - UDP JSON API (default udp://127.0.0.1:8086): real-time EffectPipeline external override

Uses only Python standard library modules (no pip install required).
"""

import argparse
import json
import math
import socket
import sys
import time
import urllib.error
import urllib.parse
import urllib.request


# UDP protocol constants (must match EffectPipelineUdpListener.cs)
UDP_MAX_SAMPLES = 21
PLUGIN_SAMPLE_RATE_HZ = 500.0

PEDAL_MAP = {
    "0": 0, "clutch": 0,
    "1": 1, "brake": 1,
    "2": 2, "throttle": 2,
}

OFFSET_TYPE_MAP = {
    "force": "force", "force_n": "force", "1": "force",
    "angle": "angle", "angle_deg": "angle", "2": "angle",
    "rel": "rel", "relative": "rel", "forcerelative": "rel", "3": "rel",
}


def parse_pedal(raw: str) -> int:
    key = str(raw).strip().lower()
    if key not in PEDAL_MAP:
        raise ValueError(f"Invalid pedal '{raw}' (expected 0/1/2 or clutch/brake/throttle)")
    return PEDAL_MAP[key]


def parse_offset_type(raw: str) -> int:
    key = str(raw).strip().lower()
    if key not in OFFSET_TYPE_MAP:
        raise ValueError(f"Invalid offset type '{raw}' (expected force, angle, or rel)")
    return OFFSET_TYPE_MAP[key]


def http_request(base_url: str, method: str, path: str, body=None):
    url = base_url.rstrip("/") + path
    data = None
    headers = {}
    if body is not None:
        data = json.dumps(body).encode("utf-8")
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=5) as resp:
            raw = resp.read().decode("utf-8")
            return resp.status, json.loads(raw) if raw else {}
    except urllib.error.HTTPError as e:
        raw = e.read().decode("utf-8", errors="replace")
        try:
            payload = json.loads(raw)
        except json.JSONDecodeError:
            payload = {"raw": raw}
        return e.code, payload


def print_json(obj):
    print(json.dumps(obj, indent=2, ensure_ascii=False))


def pack_udp_single(pedal: int, offset_type: str, value: float) -> bytes:
    return json.dumps({
        "pedal": pedal,
        "type": offset_type,
        "value": round(float(value), 5),
    }).encode("utf-8")


def pack_udp_batch(pedal: int, offset_type: str, samples) -> bytes:
    count = len(samples)
    if count < 1 or count > UDP_MAX_SAMPLES:
        raise ValueError(f"Batch sample count must be 1..{UDP_MAX_SAMPLES}, got {count}")
    return json.dumps({
        "pedal": pedal,
        "type": offset_type,
        "samples": [round(float(v), 5) for v in samples],
    }).encode("utf-8")


def cmd_state(args):
    status, data = http_request(args.url, "GET", "/api/state")
    print(f"HTTP {status}")
    print_json(data)


def cmd_outputs(args):
    status, data = http_request(args.url, "GET", "/api/scripts/outputs")
    print(f"HTTP {status}")
    print_json(data)


def cmd_config_get(args):
    pedal = parse_pedal(args.pedal)
    status, data = http_request(args.url, "GET", f"/api/config?pedal={pedal}")
    print(f"HTTP {status}")
    print_json(data)


def cmd_config_set(args):
    pedal = parse_pedal(args.pedal)
    patch = json.loads(args.json)
    if not isinstance(patch, dict):
        raise ValueError("--json must be a JSON object")
    status, data = http_request(args.url, "POST", f"/api/config?pedal={pedal}", patch)
    print(f"HTTP {status}")
    print_json(data)


def cmd_config_test(args):
    pedal = parse_pedal(args.pedal)

    print("1) Verify missing pedal is rejected with HTTP 400...")
    status, err = http_request(args.url, "POST", "/api/config", {"maxForce": 50})
    print(f"   HTTP {status}: {err}")
    if status != 400:
        print("   WARNING: expected HTTP 400 when 'pedal' is omitted!")

    print(f"2) Read current config for pedal {pedal}...")
    status, orig_resp = http_request(args.url, "GET", f"/api/config?pedal={pedal}")
    print(f"   HTTP {status}")
    if status != 200:
        print_json(orig_resp)
        sys.exit(1)

    orig_cfg = orig_resp["config"]
    orig_max_force = float(orig_cfg["maxForce"])
    test_max_force = args.max_force if args.max_force is not None else (
        max(1.0, orig_max_force - 1.0) if orig_max_force > 2.0 else orig_max_force + 1.0
    )

    print(f"3) Update maxForce: {orig_max_force} -> {test_max_force} (live RAM only)...")
    status, upd_resp = http_request(args.url, "POST", f"/api/config?pedal={pedal}", {
        "maxForce": test_max_force,
    })
    print(f"   HTTP {status}, new maxForce={upd_resp.get('config', {}).get('maxForce')}")

    print("4) Read back to confirm...")
    status, verify_resp = http_request(args.url, "GET", f"/api/config?pedal={pedal}")
    actual = verify_resp.get("config", {}).get("maxForce")
    print(f"   HTTP {status}, verified maxForce={actual}")

    if args.restore:
        print(f"5) Restore original maxForce -> {orig_max_force}...")
        status, rest_resp = http_request(args.url, "POST", f"/api/config?pedal={pedal}", {
            "maxForce": orig_max_force,
        })
        print(f"   HTTP {status}, restored maxForce={rest_resp.get('config', {}).get('maxForce')}")


def cmd_configs(args):
    query = ""
    if args.pedal is not None:
        pedal = parse_pedal(args.pedal)
        query = f"?pedal={pedal}"
    status, data = http_request(args.url, "GET", f"/api/configs{query}")
    print(f"HTTP {status}")
    print_json(data)


def cmd_config_apply(args):
    pedal = parse_pedal(args.pedal)
    body = {"pedal": pedal, "fileName": args.file_name}
    status, data = http_request(args.url, "POST", "/api/configs/apply", body)
    print(f"HTTP {status}")
    print_json(data)


def cmd_udp_stream(args):
    pedal = parse_pedal(args.pedal)
    offset_type = parse_offset_type(args.type)
    rate_hz = max(1.0, float(args.rate))
    period_s = 1.0 / rate_hz
    duration_s = max(0.1, float(args.duration))
    freq_hz = float(args.freq)
    amp = float(args.amp)

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    target = (args.udp_host, args.udp_port)

    print(
        f"Streaming UDP to {target[0]}:{target[1]} | pedal={pedal} | type={args.type}({offset_type}) | "
        f"mode={args.mode} | rate={rate_hz:.1f} Hz | wave={freq_hz:.1f} Hz, amp={amp} | duration={duration_s:.1f}s"
    )

    t0 = time.perf_counter()
    next_tick = t0
    packets = 0
    sample_index = 0

    try:
        while True:
            now = time.perf_counter()
            elapsed = now - t0
            if elapsed >= duration_s:
                break

            if args.mode == "single":
                value = amp * math.sin(2.0 * math.pi * freq_hz * elapsed)
                pkt = pack_udp_single(pedal, offset_type, value)
            else:
                # Pack enough 500 Hz samples to cover this send interval (capped at 21)
                n_samples = max(1, min(UDP_MAX_SAMPLES, int(round(PLUGIN_SAMPLE_RATE_HZ / rate_hz))))
                samples = [
                    amp * math.sin(2.0 * math.pi * freq_hz * ((sample_index + i) / PLUGIN_SAMPLE_RATE_HZ))
                    for i in range(n_samples)
                ]
                sample_index += n_samples
                pkt = pack_udp_batch(pedal, offset_type, samples)

            sock.sendto(pkt, target)
            packets += 1

            next_tick += period_s
            sleep_s = next_tick - time.perf_counter()
            if sleep_s > 0:
                time.sleep(sleep_s)
    except KeyboardInterrupt:
        print("\nInterrupted by user.")
    finally:
        # Send explicit 0 before stopping; plugin also auto-clears after 150 ms timeout.
        sock.sendto(pack_udp_single(pedal, offset_type, 0.0), target)
        sock.close()

    print(f"Done. Sent {packets} packets (plus final zero). Pedal channel fades out automatically.")


def build_parser():
    p = argparse.ArgumentParser(description="DIY FFB Pedal API standalone test client")
    p.add_argument("--url", default="http://127.0.0.1:8085", help="HTTP API base URL (default: http://127.0.0.1:8085)")
    p.add_argument("--udp-host", default="127.0.0.1", help="UDP host (default: 127.0.0.1)")
    p.add_argument("--udp-port", type=int, default=8086, help="UDP port (default: 8086)")

    sub = p.add_subparsers(dest="command", required=True)

    sub.add_parser("state", help="GET /api/state").set_defaults(func=cmd_state)
    sub.add_parser("outputs", help="GET /api/scripts/outputs").set_defaults(func=cmd_outputs)

    cg = sub.add_parser("config-get", help="GET /api/config?pedal=...")
    cg.add_argument("--pedal", required=True, help="0/1/2 or clutch/brake/throttle")
    cg.set_defaults(func=cmd_config_get)

    cs = sub.add_parser("config-set", help="POST /api/config?pedal=... with partial JSON patch (live RAM only)")
    cs.add_argument("--pedal", required=True, help="0/1/2 or clutch/brake/throttle")
    cs.add_argument("--json", required=True, help='JSON object patch, e.g. \'{"maxForce": 45}\'')
    cs.set_defaults(func=cmd_config_set)

    ct = sub.add_parser("config-test", help="Run round-trip config validation (incl. missing-pedal 400 check)")
    ct.add_argument("--pedal", required=True, help="0/1/2 or clutch/brake/throttle")
    ct.add_argument("--max-force", type=float, default=None, help="Temporary maxForce value to test")
    ct.add_argument("--restore", action="store_true", default=True, help="Restore original value (default: on)")
    ct.add_argument("--no-restore", dest="restore", action="store_false", help="Leave modified value active")
    ct.set_defaults(func=cmd_config_test)

    cl = sub.add_parser("configs", help="GET /api/configs")
    cl.add_argument("--pedal", default=None, help="Optional pedal filter (0/1/2 or name)")
    cl.set_defaults(func=cmd_configs)

    ca = sub.add_parser("config-apply", help="POST /api/configs/apply (live RAM only)")
    ca.add_argument("--pedal", required=True, help="0/1/2 or clutch/brake/throttle")
    ca.add_argument("--file-name", required=True, help="Config file name, e.g. GT3.json")
    ca.set_defaults(func=cmd_config_apply)

    us = sub.add_parser("udp-stream", help="Stream sine wave over UDP into EffectPipeline external override")
    us.add_argument("--pedal", required=True, help="0/1/2 or clutch/brake/throttle")
    us.add_argument("--type", required=True, choices=["force", "angle", "rel"], help="Offset type")
    us.add_argument("--mode", default="single", choices=["single", "batch"], help="UDP payload mode (default: single)")
    us.add_argument("--rate", type=float, default=200.0, help="UDP send rate in Hz (default: 200)")
    us.add_argument("--freq", type=float, default=5.0, help="Sine wave frequency in Hz (default: 5)")
    us.add_argument("--amp", type=float, default=0.5, help="Amplitude (deg for angle, N for force, ratio for rel)")
    us.add_argument("--duration", type=float, default=3.0, help="Duration in seconds (default: 3)")
    us.set_defaults(func=cmd_udp_stream)

    return p


def main():
    parser = build_parser()
    args = parser.parse_args()
    try:
        args.func(args)
    except Exception as ex:
        print(f"ERROR: {ex}", file=sys.stderr)
        sys.exit(1)


if __name__ == "__main__":
    main()
