"""Fail-closed namespace inspection; no network probes or interface mutation."""
import ipaddress
import json
import subprocess
import sys

FIXTURE = ipaddress.ip_network("192.168.250.0/24")
FIXTURE_IP = ipaddress.ip_address("192.168.250.10")
PEER_IP = ipaddress.ip_address("192.168.250.11")
LO4 = ipaddress.ip_network("127.0.0.0/8")
LO6 = ipaddress.ip_network("::1/128")
LINK6 = ipaddress.ip_network("fe80::/64")
MULTI6 = ipaddress.ip_network("ff00::/8")
TUNNELS = {
    "ipip": {"ipip", "tunnel"}, "sit": {"sit"}, "gre": {"gre"},
    "gretap": {"ether"}, "erspan": {"ether"}, "vti": {"ipip", "tunnel"},
    "vti6": {"tunnel6"}, "ip6gre": {"gre6", "ip6gre", "tunnel6"},
    "ip6tnl": {"tunnel6"},
}
PEERS = {"h123fixture": "h123empty", "h123empty": "h123fixture"}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def within(net, allowed):
    return net.version == allowed.version and net.subnet_of(allowed)


def validate(links, addresses, routes, phase):
    require(phase in ("initial", "fixture", "candidate"), "unknown validation phase")
    require(isinstance(links, list) and isinstance(addresses, list), "invalid link/address records")
    names = {x["ifname"]: x for x in links}
    require(len(names) == len(links) and "lo" in names, "missing loopback or duplicate interface")
    indices = {x["ifindex"]: x["ifname"] for x in links}
    require(len(indices) == len(links), "duplicate interface index")
    addr_by_name = {x["ifname"]: x for x in addresses}
    require(len(addr_by_name) == len(addresses) and set(addr_by_name) == set(names),
            "address and link enumeration differ")
    require(phase == "initial" or set(PEERS).issubset(names), "fixture interfaces missing")
    saw_lo4 = False
    saw_fixture_ip = False
    saw_peer_ip = False
    for name, link in names.items():
        flags = set(link["flags"])
        kind = link.get("linkinfo", {}).get("info_kind")
        link_type = link["link_type"]
        record = addr_by_name[name]
        require(record["ifindex"] == link["ifindex"], f"{name}: inconsistent interface index")
        entries = record["addr_info"]
        require(isinstance(entries, list), f"{name}: invalid address list")
        if name == "lo":
            require(link_type == "loopback" and {"LOOPBACK", "UP"} <= flags
                    and "master" not in link and "link_netnsid" not in link,
                    "invalid loopback link")
            for entry in entries:
                network = ipaddress.ip_network(f'{entry["local"]}/{entry["prefixlen"]}', strict=False)
                require(entry["scope"] == "host" and (within(network, LO4) or within(network, LO6)),
                        f"loopback: unexpected address {network}")
                if entry["local"] == "127.0.0.1":
                    saw_lo4 = True
        elif phase in ("fixture", "candidate") and name in PEERS:
            require(kind == "veth" and link_type == "ether" and "UP" in flags
                    and "master" not in link and "link_netnsid" not in link
                    and (link.get("link") == PEERS[name] or indices.get(link.get("link_index")) == PEERS[name])
                    and ("link" not in link or link["link"] == PEERS[name])
                    and ("link_index" not in link or indices.get(link["link_index"]) == PEERS[name]),
                    f"{name}: not the expected same-namespace veth peer")
            for entry in entries:
                ip = ipaddress.ip_address(entry["local"])
                net = ipaddress.ip_network(f'{ip}/{entry["prefixlen"]}', strict=False)
                if name == "h123fixture" and ip == FIXTURE_IP and net == FIXTURE:
                    require(entry["scope"] == "global", "fixture address scope mismatch")
                    saw_fixture_ip = True
                elif phase == "candidate" and name == "h123empty" and ip == PEER_IP and net == FIXTURE:
                    require(entry["scope"] == "global", "candidate address scope mismatch")
                    saw_peer_ip = True
                else:
                    require(within(net, LINK6) and entry["scope"] == "link",
                            f"{name}: unexpected address {net}")
        else:
            require(kind in TUNNELS and link_type in TUNNELS[kind],
                    f"{name}: unexpected non-loopback link kind/type {kind}/{link_type}")
            require(not flags.intersection({"UP", "LOWER_UP", "RUNNING", "DORMANT"})
                    and link["operstate"] == "DOWN"
                    and "master" not in link and "link_netnsid" not in link,
                    f"{name}: tunnel is not administratively and operationally down")
            require(not entries, f"{name}: inert tunnel has assigned addresses")
            data = link["linkinfo"].get("info_data", {})
            require(all(data.get(key) in (None, "", "any", "0.0.0.0", "::")
                        for key in ("local", "remote"))
                    and data.get("link") in (None, 0, "0"),
                    f"{name}: configured tunnel endpoint or underlying link")
    require(saw_lo4, "127.0.0.1 missing")
    require(phase == "initial" or saw_fixture_ip, "controlled fixture address missing")
    require(phase != "candidate" or saw_peer_ip, "controlled candidate address missing")
    for family, entries in routes.items():
        require(family in (4, 6) and isinstance(entries, list), "invalid route records")
        for route in entries:
            dst = route.get("dst", "default")
            dev = route.get("dev")
            require(dst != "default" and not any(k in route for k in
                    ("gateway", "via", "nexthops", "nhid", "encap")),
                    f"IPv{family}: default or forwarded route {route}")
            net = ipaddress.ip_network(dst, strict=False)
            require(net.version == family and net.prefixlen != 0
                    and route.get("type", "unicast") in {"unicast", "local", "broadcast", "multicast"},
                    f"IPv{family}: unsafe route {route}")
            allowed = (LO4, LO6, MULTI6) if dev == "lo" else (
                (FIXTURE, LINK6, MULTI6) if phase in ("fixture", "candidate") and dev in PEERS else ())
            require(any(within(net, n) for n in allowed), f"IPv{family}: unexpected route {route}")
    require(set(routes) == {4, 6}, "both route families required")


def read_ip(*args):
    return json.loads(subprocess.check_output(["ip", "-j", *args], text=True))


if __name__ == "__main__":
    try:
        phase = sys.argv[1]
        links = read_ip("-d", "link", "show")
        addresses = read_ip("addr", "show")
        routes = {4: read_ip("-4", "route", "show", "table", "all"),
                  6: read_ip("-6", "route", "show", "table", "all")}
        # Preserve complete observations in protected stdout even on rejection.
        print(json.dumps({"phase": phase, "links": links, "addresses": addresses, "routes": routes}, indent=2), flush=True)
        validate(links, addresses, routes, phase)
        print(f"PASS {phase}: namespace isolation verified")
    except (OSError, subprocess.SubprocessError, ValueError, TypeError, KeyError, IndexError) as exc:
        print(f"Network isolation refused: {exc}", file=sys.stderr)
        sys.exit(2)
