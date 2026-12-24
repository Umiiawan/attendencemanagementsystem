# H09 — Network Troubleshooting

## Observed customer scenario (reference)

- Computer Wi-Fi IPv4 `192.168.18.18/24`, gateway `192.168.18.1`, Ethernet disconnected.
- Previously registered device `192.168.18.101`, configured port `4370`, protocol ZKTeco TCP.
- `Test-NetConnection` reported `PingSucceeded: False`, `TcpTestSucceeded: False`,
  `DestinationHostUnreachable`.

The AM branding on the terminal does **not** prove ZKTeco compatibility. Discovery must not rely
on the previously configured IP or a photograph.

## How H09.2 addresses this

1. **Eligible interfaces** — Wi-Fi is active and discovered; the disconnected Ethernet is shown and
   excluded from scope.
2. **Scope** — `192.168.18.0/24` is a bounded private scope; the registered device
   `192.168.18.101` is prioritized and probed first.
3. **Port probing** — `4370` is probed even though the device does not answer ICMP ping and the
   old engine only probed `80`. An open `4370` yields a "possible biometric" candidate with a
   `zkteco-tcp` hint, plus a reachability verdict.
4. **Honest reporting** — a candidate that answers no probed port is reported as
   `UnreachableKnownDevice` (registered) or omitted (no evidence), never invented as reachable.

## Explanation of incomplete coverage

- A device on a different subnet than every active interface is not within scope and may not be
  discovered by IPv4 subnet probing.
- An Ethernet interface with no IPv4 (APIPA/DHCP failure) yields no scannable subnet; only
  link-local `/24` is bounded-scanned.
- A stale ARP entry is evidence of presence, not connectivity.

## What H09.2 deliberately does NOT do

- Modify IP addresses, routes, firewall rules, DHCP or Wi-Fi settings (H09.5).
- Disable the Windows Firewall.
- Scan public ranges, VPN/Docker/virtual/tunnel interfaces, or arbitrary remote networks.
- Perform a full `1–65535` port scan.
- Guess credentials or authenticate automatically.

## Diagnostics (unchanged from H09.1)

`POST /api/v1/devices/network/diagnose` reports `OK`, `NoIP`, `LinkLocalOnly`,
`DifferentSubnet`, `NoLink`, or `Unreachable`, and — when the device is on a different subnet —
a recommended secondary IP with a conflict warning. A failed ping does not prove an address is
unused, so recommendations are read-only.
