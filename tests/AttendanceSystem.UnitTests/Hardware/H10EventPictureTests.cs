using System.Net;
using AttendanceSystem.DAL;
using AttendanceSystem.DAL.Drivers;
using Xunit;

namespace AttendanceSystem.UnitTests.Hardware;

public sealed class H10EventPictureTests
{
    private static readonly DeviceConnection Device = new("192.168.1.25", 443, "https", "test", "fixture");
    [Theory]
    [InlineData("/ISAPI/AccessControl/eventPicture/1", true)]
    [InlineData("https://192.168.1.25/ISAPI/event/photo.jpg", true)]
    [InlineData("http://192.168.1.25/ISAPI/event/photo.jpg", false)]
    [InlineData("https://192.168.1.26/photo.jpg", false)]
    [InlineData("https://192.168.1.25:444/photo.jpg", false)]
    [InlineData("https://user:secret@192.168.1.25/photo.jpg", false)]
    [InlineData("//example.com/photo.jpg", false)]
    [InlineData("file:///etc/passwd", false)]
    public void OnlyRegisteredLocalOrigin(string url, bool expected)
        => Assert.Equal(expected, HikvisionEventPicture.TryResolve(Device, url, out _));

    [Fact]
    public void RejectPublicAndLoopback()
    {
        Assert.False(HikvisionEventPicture.TryResolve(Device with { IpAddress = "8.8.8.8" }, "/photo.jpg", out _));
        Assert.False(HikvisionEventPicture.TryResolve(Device with { IpAddress = "127.0.0.1" }, "/photo.jpg", out _));
    }

    [Fact]
    public async Task RejectNonImageOrOversizedResponse()
    {
        var text = new ByteArrayContent(new byte[20]);
        text.Headers.ContentType = new("text/html");
        Assert.Null(await HikvisionEventPicture.DownloadAsync(Device, "/photo.jpg", default, new Handler(text)));
        var large = new ByteArrayContent(new byte[5 * 1024 * 1024 + 1]);
        large.Headers.ContentType = new("image/jpeg");
        Assert.Null(await HikvisionEventPicture.DownloadAsync(Device, "/photo.jpg", default, new Handler(large)));
    }

    private sealed class Handler(HttpContent content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }
}
