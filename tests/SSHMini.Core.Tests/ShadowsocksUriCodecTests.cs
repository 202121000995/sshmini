using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class ShadowsocksUriCodecTests
{
    [Fact]
    public void Parse_LegacyBase64Link_ExtractsFieldsAndTag()
    {
        var link = ShadowsocksUriCodec.Parse("ss://YWVzLTI1Ni1nY206c0VzSjBOTXhMSXQ4SUAxMTkuOTEuNjAuMzQ6MTMwMDE#HK|nube-hkg-txgz");

        Assert.NotNull(link);
        Assert.Equal("aes-256-gcm", link!.Method);
        Assert.Equal("sEsJ0NMxLIt8I", link.Password);
        Assert.Equal("119.91.60.34", link.Host);
        Assert.Equal(13001, link.Port);
        Assert.Equal("HK|nube-hkg-txgz", link.Tag);
    }

    [Fact]
    public void Parse_Sip002Blake3Link_Extracts2022Fields()
    {
        var link = ShadowsocksUriCodec.Parse("ss://MjAyMi1ibGFrZTMtYWVzLTEyOC1nY206L0dBMklUZHBDMmxKZk5SYWdZMnVvUT09@80.66.196.18:8885#\uD83C\uDDFA\uD83C\uDDF8%20localhost%20shadowsocks");

        Assert.NotNull(link);
        Assert.Equal("2022-blake3-aes-128-gcm", link!.Method);
        Assert.Equal("/GA2ITdpC2lJfNRagY2uoQ==", link.Password);
        Assert.Equal("80.66.196.18", link.Host);
        Assert.Equal(8885, link.Port);
    }

    [Fact]
    public void Parse_RejectsNonShadowsocksLink()
    {
        Assert.Null(ShadowsocksUriCodec.Parse("https://example.com"));
        Assert.Null(ShadowsocksUriCodec.Parse("ss://not-base64@@invalid"));
    }
}