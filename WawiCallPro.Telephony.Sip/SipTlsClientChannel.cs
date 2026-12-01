using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using SIPSorcery.SIP;

namespace WawiCallPro.Telephony.Sip;

internal sealed class SipTlsClientChannel(IPEndPoint local, string registrar) : SIPTLSChannel(local)
{
    private int _handshakeFailed;
    internal bool HandshakeFailed => Volatile.Read(ref _handshakeFailed) != 0;

    protected override async Task<SocketError> OnClientConnect(SIPStreamConnection connection, string serverCertificateName)
    {
        var stream = new SslStream(new NetworkStream(connection.StreamSocket, ownsSocket: true));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            // SIPSorcery 10.0.17 can leave a failed authentication task unobserved.
            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = string.IsNullOrEmpty(serverCertificateName) ? registrar : serverCertificateName
            }, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            stream.Dispose();
            if (exception is not (AuthenticationException or IOException or OperationCanceledException)) throw;
            Volatile.Write(ref _handshakeFailed, 1);
            return exception is OperationCanceledException ? SocketError.TimedOut : SocketError.ProtocolNotSupported;
        }

        Volatile.Write(ref _handshakeFailed, 0);
        connection.SslStream = new SIPStreamWrapper(stream);
        connection.SslStreamBuffer = new byte[2 * SIPStreamConnection.MaxSIPTCPMessageSize];
        _ = ReceiveAsync(connection, stream);
        return SocketError.Success;
    }

    private async Task ReceiveAsync(SIPStreamConnection connection, SslStream stream)
    {
        var reason = SocketError.ConnectionReset;
        try
        {
            while (true)
            {
                var buffer = connection.SslStreamBuffer.AsMemory(connection.RecvEndPosn);
                var received = await stream.ReadAsync(buffer).ConfigureAwait(false);
                if (received == 0) break;
                connection.ExtractSIPMessages(this, connection.SslStreamBuffer, received);
            }
        }
        catch (ObjectDisposedException) { reason = SocketError.Disconnecting; }
        catch (SocketException error) { reason = error.SocketErrorCode; }
        catch (IOException error) when (error.InnerException is SocketException socket) { reason = socket.SocketErrorCode; }
        catch (Exception) { reason = SocketError.Fault; }
        finally
        {
            OnSIPStreamDisconnected(connection, reason);
            stream.Dispose();
        }
    }
}
