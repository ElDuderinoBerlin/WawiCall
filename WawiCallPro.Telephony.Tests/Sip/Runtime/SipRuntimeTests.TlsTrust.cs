using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.Telephony.Tests;

public sealed partial class SipRuntimeTests
{
    [TestMethod]
    public async Task TlsRegistrationRejectsUntrustedCertificateEvenWhenEndpointNameMatches()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=isolated-sip", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddMinutes(-1), now.AddMinutes(10));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var udpSettings = await fixture.UseTlsAsync(((IPEndPoint)listener.LocalEndpoint).Port);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await fixture.Runtime.ConnectAsync(deadline.Token);
        using (var client = await listener.AcceptTcpClientAsync(deadline.Token))
        using (var stream = new SslStream(client.GetStream()))
        {
            try
            {
                await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = certificate
                }, deadline.Token);
                var received = await stream.ReadAsync(new byte[1], deadline.Token);
                Assert.AreEqual(0, received, "The client must not send SIP data to an untrusted registrar.");
            }
            catch (Exception error) when (error is AuthenticationException or IOException)
            {
                // The client may send the certificate alert before or after server authentication completes.
            }
            await UntilAsync(() => fixture.Runtime.Registration.ErrorCode == "TlsHandshakeFailed");
            Assert.AreEqual(RegistrationState.Reconnecting, fixture.Runtime.Registration.State);
        }

        await fixture.Runtime.DisconnectAsync(deadline.Token);
        Assert.IsFalse(fixture.Leases.Active);
        await fixture.RestoreSettingsAsync(udpSettings);
        await fixture.Runtime.ConnectAsync(deadline.Token);
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        Assert.IsNull(fixture.Runtime.Registration.ErrorCode);
        Assert.AreEqual(0, fixture.Media.Created);
    }
}
