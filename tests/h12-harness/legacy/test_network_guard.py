import unittest
from copy import deepcopy
from network_guard import validate, TUNNELS


def addr(index, name, *entries):
    return {"ifindex": index, "ifname": name, "addr_info": [
        {"local": ip, "prefixlen": prefix, "scope": scope} for ip, prefix, scope in entries]}


def initial():
    links = [{"ifindex": 1, "ifname": "lo", "link_type": "loopback", "flags": ["LOOPBACK", "UP", "LOWER_UP"], "operstate": "UNKNOWN"}]
    addresses = [addr(1, "lo", ("127.0.0.1", 8, "host"), ("::1", 128, "host"))]
    for i, (name, kind, typ) in enumerate([
        ("erspan0","erspan","ether"), ("gre0","gre","gre"), ("gretap0","gretap","ether"),
        ("ip6_vti0","vti6","tunnel6"), ("ip6gre0","ip6gre","gre6"),
        ("ip6tnl0","ip6tnl","tunnel6"), ("ip_vti0","vti","ipip"), ("sit0","sit","sit"), ("tunl0","ipip","ipip")], 2):
        links.append({"ifindex": i, "ifname": name, "link_type": typ, "flags": ["NOARP"], "operstate": "DOWN",
                      "linkinfo": {"info_kind": kind, "info_data": {"local":"any","remote":"any"}}})
        addresses.append(addr(i, name))
    routes = {4:[{"dst":"127.0.0.0/8","dev":"lo","type":"local"}],
              6:[{"dst":"::1","dev":"lo","type":"local"}, {"dst":"ff00::/8","dev":"lo","type":"multicast"}]}
    return links, addresses, routes


def fixture():
    l, a, r = initial()
    l += [{"ifindex":20,"ifname":"h123fixture","link_type":"ether","flags":["UP","LOWER_UP"],"link":"h123empty","linkinfo":{"info_kind":"veth"}},
          {"ifindex":21,"ifname":"h123empty","link_type":"ether","flags":["UP","LOWER_UP"],"link_index":20,"linkinfo":{"info_kind":"veth"}}]
    a += [addr(20,"h123fixture",("192.168.250.10",24,"global"),("fe80::1",64,"link")), addr(21,"h123empty",("fe80::2",64,"link"))]
    r[4] += [{"dst":"192.168.250.0/24","dev":"h123fixture"},{"dst":"192.168.250.10","dev":"h123fixture","type":"local"}]
    r[6] += [{"dst":"fe80::/64","dev":"h123empty"},{"dst":"ff00::/8","dev":"h123fixture","type":"multicast"}]
    return l,a,r


class NetworkGuardTests(unittest.TestCase):
    def test_loopback_only(self):
        l,a,r=initial();validate(l[:1],a[:1],r,"initial")
    def test_inert_kernel_tunnels(self): validate(*initial(),"initial")
    def test_expected_veth_pair(self): validate(*fixture(),"fixture")
    def test_candidate_peer(self):
        l,a,r=fixture();a[-1]["addr_info"].append({"local":"192.168.250.11","prefixlen":24,"scope":"global"})
        r[4].append({"dst":"192.168.250.11","dev":"h123empty","type":"local"})
        validate(l,a,r,"candidate")
        with self.assertRaises(ValueError): validate(l,a,r,"fixture")
        a[-1]["addr_info"].append({"local":"192.168.250.12","prefixlen":24,"scope":"global"})
        with self.assertRaises(ValueError): validate(l,a,r,"candidate")
    def test_candidate_missing_peer(self):
        with self.assertRaises(ValueError): validate(*fixture(),"candidate")
    def test_active_tunnel(self):
        l,a,r=initial();l[1]["flags"].append("UP")
        with self.assertRaises(ValueError): validate(l,a,r,"initial")
    def test_operational_tunnel(self):
        l,a,r=initial();l[1]["operstate"]="UP"
        with self.assertRaises(ValueError): validate(l,a,r,"initial")
    def test_tunnel_address(self):
        l,a,r=initial();a[1]["addr_info"]=[{"local":"10.0.0.2","prefixlen":24,"scope":"global"}]
        with self.assertRaises(ValueError): validate(l,a,r,"initial")
    def test_unexpected_physical_interface(self):
        l,a,r=initial();l.append({"ifindex":30,"ifname":"eth0","link_type":"ether","flags":["UP"],"operstate":"UP"});a.append(addr(30,"eth0"))
        with self.assertRaises(ValueError): validate(l,a,r,"initial")
    def test_default_routes(self):
        for family in (4,6):
            with self.subTest(family=family):
                l,a,r=initial();r[family].append({"dst":"default","dev":"lo"})
                with self.assertRaises(ValueError): validate(l,a,r,"initial")
    def test_external_specific_route(self):
        l,a,r=initial();r[4].append({"dst":"10.8.0.0/24","dev":"lo","table":100})
        with self.assertRaises(ValueError): validate(l,a,r,"initial")
    def test_external_gateway(self):
        l,a,r=fixture();r[4].append({"dst":"192.168.250.0/24","dev":"h123fixture","gateway":"192.168.250.1"})
        with self.assertRaises(ValueError): validate(l,a,r,"fixture")
    def test_external_peer(self):
        l,a,r=fixture();l[-1]["link_netnsid"]=0
        with self.assertRaises(ValueError): validate(l,a,r,"fixture")
    def test_fixture_unexpected_ip(self):
        l,a,r=fixture();a[-1]["addr_info"].append({"local":"10.0.0.1","prefixlen":24,"scope":"global"})
        with self.assertRaises(ValueError): validate(l,a,r,"fixture")
    def test_configured_tunnel_endpoint(self):
        l,a,r=initial();l[1]["linkinfo"]["info_data"]["remote"]="10.0.0.1"
        with self.assertRaises(ValueError): validate(l,a,r,"initial")
    def test_incomplete_routes(self):
        l,a,r=initial();del r[6]
        with self.assertRaises(ValueError):validate(l,a,r,"initial")

if __name__ == "__main__": unittest.main()
