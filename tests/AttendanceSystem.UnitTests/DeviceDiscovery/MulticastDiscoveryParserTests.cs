using System.Collections.Generic;
using System.Net;
using System.Text;
using AttendanceSystem.Application.Common.Network.Discovery;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceDiscovery;

public class MulticastDiscoveryParserTests
{
    private static void AppendName(List<byte> bytes, string name)
    {
        foreach (var label in name.Split('.'))
        {
            var raw = Encoding.ASCII.GetBytes(label);
            bytes.Add((byte)raw.Length);
            bytes.AddRange(raw);
        }
        bytes.Add(0);
    }

    private static byte[] Header(int answers) => new byte[] { 0, 0, 0x84, 0x00, 0, 0, 0, (byte)answers, 0, 0, 0, 0 };

    [Fact]
    public void Dns_ParsesARecord()
    {
        var message = new List<byte>(Header(1));
        AppendName(message, "printer.local");
        message.AddRange(new byte[] { 0, 1, 0, 1, 0, 0, 0, 120, 0, 4, 192, 168, 1, 50 });

        var records = DnsMessageParser.Parse(message.ToArray());

        var record = Assert.Single(records);
        Assert.Equal("printer.local", record.Name);
        Assert.Equal("192.168.1.50", record.Address!.ToString());
    }

    [Fact]
    public void Dns_ParsesPtrSrvAndTxt()
    {
        var message = new List<byte>(Header(3));
        AppendName(message, "_http._tcp.local");
        message.AddRange(new byte[] { 0, 12, 0, 1, 0, 0, 0, 120 });
        var rdata = new List<byte>(); AppendName(rdata, "mydevice._http._tcp.local");
        message.AddRange(new byte[] { 0, (byte)rdata.Count }); message.AddRange(rdata);

        AppendName(message, "mydevice._http._tcp.local");
        message.AddRange(new byte[] { 0, 33, 0, 1, 0, 0, 0, 120 });
        var srv = new List<byte> { 0, 0, 0, 0, 0x1f, 0x90 }; // priority/weight 0, port 8080
        AppendName(srv, "mydevice.local");
        message.AddRange(new byte[] { 0, (byte)srv.Count }); message.AddRange(srv);

        AppendName(message, "mydevice._http._tcp.local");
        message.AddRange(new byte[] { 0, 16, 0, 1, 0, 0, 0, 120, 0, 10 });
        message.AddRange(Encoding.ASCII.GetBytes("\x09model=XYZ"[..10]));

        var records = DnsMessageParser.Parse(message.ToArray());

        Assert.Contains(records, r => r.Type == (int)DnsRecordType.Ptr && r.Target == "mydevice._http._tcp.local");
        Assert.Contains(records, r => r.Type == (int)DnsRecordType.Srv && r.Port == 8080 && r.Target == "mydevice.local");
        Assert.Contains(records, r => r.Type == (int)DnsRecordType.Txt && r.Text!.Any(t => t.Contains("model=XYZ")));
    }

    [Fact]
    public void Dns_CompressionPointerLoop_IsRejectedWithoutHanging()
    {
        // Answer name at offset 12 points to itself.
        var message = new List<byte>(Header(1));
        message.AddRange(new byte[] { 0xC0, 0x0C }); // pointer to offset 12
        message.AddRange(new byte[] { 0, 1, 0, 1, 0, 0, 0, 120, 0, 4, 192, 168, 1, 50 });

        var records = DnsMessageParser.Parse(message.ToArray());

        Assert.Empty(records);
    }

    [Fact]
    public void Dns_TruncatedAndMalformed_ReturnEmptyWithoutThrowing()
    {
        Assert.Empty(DnsMessageParser.Parse(null));
        Assert.Empty(DnsMessageParser.Parse(new byte[] { 1, 2, 3 }));
        Assert.Empty(DnsMessageParser.Parse(new byte[] { 0, 0, 0x84, 0, 0, 1, 0, 1, 0, 0, 0, 0, 0xFF, 0xFF }));
    }

    [Fact]
    public void Mdns_BuildsEvidenceForARecords()
    {
        var message = new List<byte>(Header(2));
        AppendName(message, "_http._tcp.local");
        message.AddRange(new byte[] { 0, 12, 0, 1, 0, 0, 0, 120 });
        var ptr = new List<byte>(); AppendName(ptr, "mydevice._http._tcp.local");
        message.AddRange(new byte[] { 0, (byte)ptr.Count }); message.AddRange(ptr);

        AppendName(message, "mydevice.local");
        message.AddRange(new byte[] { 0, 1, 0, 1, 0, 0, 0, 120, 0, 4, 192, 168, 1, 51 });

        var evidence = MdnsResponseParser.Parse(new[] { (byte[]?)message.ToArray() });

        var item = Assert.Single(evidence);
        Assert.Equal("192.168.1.51", item.Address.ToString());
        Assert.Contains("mydevice._http._tcp.local", item.Services);
    }

    [Fact]
    public void Ssdp_ParsesValidResponseAndRejectsMalformed()
    {
        const string response =
            "HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=1800\r\nST: upnp:rootdevice\r\nUSN: uuid:1234::upnp:rootdevice\r\nSERVER: Linux/1.0 UPnP/1.0\r\nLOCATION: http://192.168.1.1:1900/desc.xml\r\n\r\n";

        var parsed = SsdpResponseParser.Parse(response);

        Assert.NotNull(parsed);
        Assert.Equal("upnp:rootdevice", parsed!.St);
        Assert.Equal("uuid:1234::upnp:rootdevice", parsed.Usn);
        Assert.Equal("Linux/1.0 UPnP/1.0", parsed.Server);
        Assert.Equal("http://192.168.1.1:1900/desc.xml", parsed.Location);
        Assert.Null(SsdpResponseParser.Parse("not a response"));
        Assert.Null(SsdpResponseParser.Parse("HTTP/1.1 404 Not Found\r\n\r\n"));
    }

    [Fact]
    public void Onvif_ParsesProbeMatches()
    {
        const string xml = """
            <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope" xmlns:a="http://schemas.xmlsoap.org/ws/2004/08/addressing" xmlns:d="http://schemas.xmlsoap.org/ws/2005/04/discovery">
              <s:Body><d:ProbeMatches><d:ProbeMatch>
                <a:EndpointReference><a:Address>urn:uuid:123</a:Address></a:EndpointReference>
                <d:Types>dn:NetworkVideoTransmitter</d:Types>
                <d:Scopes>onvif://www.onvif.org/type/video_encoder</d:Scopes>
                <d:XAddrs>http://192.168.1.50/onvif/device_service</d:XAddrs>
              </d:ProbeMatch></d:ProbeMatches></s:Body>
            </s:Envelope>
            """;

        var matches = OnvifProbeMatchParser.Parse(xml);

        var match = Assert.Single(matches);
        Assert.Equal("urn:uuid:123", match.EndpointReference);
        Assert.Contains("dn:NetworkVideoTransmitter", match.Types);
        Assert.Contains("http://192.168.1.50/onvif/device_service", match.XAddrs);
    }

    [Fact]
    public void Onvif_RejectsXxeAndMalformedXml()
    {
        const string xxe = """
            <?xml version="1.0"?>
            <!DOCTYPE root [<!ENTITY xxe SYSTEM "file:///etc/passwd">]>
            <root>&xxe;</root>
            """;

        Assert.Empty(OnvifProbeMatchParser.Parse(xxe));
        Assert.Empty(OnvifProbeMatchParser.Parse("<not-closed>"));
        Assert.Empty(OnvifProbeMatchParser.Parse(null));
    }
}
