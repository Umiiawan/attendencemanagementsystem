using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AttendanceSystem.Infrastructure.DeviceFingerprinting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.UnitTests.DeviceFingerprinting;

public class LocalMacOuiProviderTests
{
    [Fact]
    public void Parse_SupportsIeeeAndSimpleFormats()
    {
        const string text = """
            # comment
            MA-L,001122,Acme Networks
            MA-M,0011223,Acme Mobile
            MA-S,001122334,Acme Sensors
            AABBCC,"Vendor, Inc"
            """;

        var entries = LocalMacOuiProvider.Parse(text);

        Assert.Equal(4, entries.Count);
        Assert.Equal("Acme Networks", entries["001122"]);
        Assert.Equal("Acme Mobile", entries["0011223"]);
        Assert.Equal("Acme Sensors", entries["001122334"]);
        Assert.Equal("Vendor, Inc", entries["aabbcc"]);
    }

    [Fact]
    public async Task ImportAndLookup_UsesLongestPrefixAndRejectsLocallyAdministered()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oui-test-{Guid.NewGuid():N}.csv");
        try
        {
            var provider = new LocalMacOuiProvider(path, NullLogger<LocalMacOuiProvider>.Instance);
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
                "MA-L,001122,Acme\nMA-M,0011223,AcmeM\nMA-S,001122334,AcmeS\nA8BBCC,VendorX\n"));

            var count = await provider.ImportAsync(stream);

            Assert.Equal(4, count);
            Assert.Equal("AcmeS", provider.Lookup("00:11:22:33:44:55"));
            Assert.Equal("AcmeM", provider.Lookup("00:11:22:3A:44:55"));
            Assert.Equal("Acme", provider.Lookup("00:11:22:FF:44:55"));
            Assert.Equal("VendorX", provider.Lookup("A8-BB-CC-11-22-33"));
            Assert.Null(provider.Lookup("02:11:22:33:44:55")); // locally administered
            Assert.Null(provider.Lookup("AA:BB:CC:11:22:33")); // AA has the locally-administered bit set
            Assert.Null(provider.Lookup("DE:AD:BE:EF:00:01")); // unknown
            Assert.Null(provider.Lookup("not-a-mac"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void NormalizeAndLocallyAdministered_AreDeterministic()
    {
        Assert.Equal("aabbccddeeff", LocalMacOuiProvider.Normalize("AA:BB:CC:DD:EE:FF"));
        Assert.Null(LocalMacOuiProvider.Normalize("AA:BB:CC"));
        Assert.True(LocalMacOuiProvider.IsLocallyAdministered("021122334455"));
        Assert.False(LocalMacOuiProvider.IsLocallyAdministered("001122334455"));
    }

    [Fact]
    public async Task Import_RejectsEmptyAndOversizedFiles()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oui-test-{Guid.NewGuid():N}.csv");
        try
        {
            var provider = new LocalMacOuiProvider(path, NullLogger<LocalMacOuiProvider>.Instance);
            using var empty = new MemoryStream();
            await Assert.ThrowsAsync<ArgumentException>(() => provider.ImportAsync(empty));

            using var oversized = new MemoryStream(new byte[5_000_001]);
            await Assert.ThrowsAsync<ArgumentException>(() => provider.ImportAsync(oversized));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
