namespace COMPEL.Tests.Configuration;

/// <summary>
///     Verifies how the "MasterServer" setting is read: only "https://" in front of the address turns HTTPS on, and no scheme is part of the address.
/// </summary>
public sealed class MasterServerAddressTests
{
    [Test]
    [Arguments("api.kongor.net", "api.kongor.net")]
    [Arguments("localhost:5555", "localhost:5555")]
    [Arguments("https.example.com:5555", "https.example.com:5555")]
    [Arguments("http://localhost:5555", "localhost:5555")]
    [Arguments("HTTP://localhost:5555", "localhost:5555")]
    public async Task An_Address_Without_HTTPS_In_Front_Uses_Plain_HTTP(string setting, string hostAndPort)
    {
        using (Assert.Multiple())
        {
            await Assert.That(MasterServerAddress.HostAndPort(setting)).IsEqualTo(hostAndPort);
            await Assert.That(MasterServerAddress.UsesHTTPS(setting)).IsFalse();
        }
    }

    [Test]
    [Arguments("https://api.kongor.net", "api.kongor.net")]
    [Arguments("HTTPS://host:5558", "host:5558")]
    public async Task An_Address_With_HTTPS_In_Front_Uses_HTTPS(string setting, string hostAndPort)
    {
        using (Assert.Multiple())
        {
            await Assert.That(MasterServerAddress.HostAndPort(setting)).IsEqualTo(hostAndPort);
            await Assert.That(MasterServerAddress.UsesHTTPS(setting)).IsTrue();
        }
    }
}
