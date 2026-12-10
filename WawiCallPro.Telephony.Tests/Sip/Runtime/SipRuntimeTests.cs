using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SIPSorcery.Media;
using SIPSorcery.Net;
using SIPSorcery.SIP;
using SIPSorcery.SIP.App;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Telephony.Sip;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Security;
using WawiCallPro.Utilities.Hosting;
using WawiCallPro.Utilities.Operations;
using WawiCallPro.Interfaces.History;

namespace WawiCallPro.Telephony.Tests;

[TestClass, DoNotParallelize]
public sealed partial class SipRuntimeTests
{
    [TestMethod]
    public async Task RealUdpRegistrationAndUnregistrationUseConfiguredPortsAndSafeStatus()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        Assert.IsTrue(fixture.Registers > 0);
        Assert.AreEqual(fixture.LocalPort, fixture.LastRegistrationPort);
        Assert.AreEqual(1, fixture.Persistence.Recoveries);
        Assert.IsFalse(fixture.Media.Created > 0, "Registration must not open an audio endpoint.");
        await fixture.Runtime.DisconnectAsync();
        Assert.AreEqual(RegistrationState.Stopped, fixture.Runtime.Registration.State);
        Assert.IsTrue(fixture.Unregisters > 0);
        using var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, fixture.LocalPort));
    }

    [TestMethod]
    public async Task RealTcpRegistrationKeepsRegistrarAndContactTransportConsistent()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.UseTcpAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        Assert.AreEqual(SIPProtocolsEnum.tcp, fixture.LastContactProtocol);
        Assert.AreEqual(fixture.LocalPort, fixture.LastRegistrationPort);
        await fixture.Runtime.DisconnectAsync();
        Assert.IsTrue(fixture.Unregisters > 0);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task LostRegistrarRecoversAutomaticallyWithoutReacquiringAccountOrOpeningAudio(bool tcp)
    {
        await using var fixture = await Fixture.CreateAsync();
        if (tcp) await fixture.UseTcpAsync();
        fixture.DropRegistrations = true;
        var states = new ConcurrentQueue<RegistrationSnapshot>();
        fixture.Runtime.RegistrationChanged += (_, change) => states.Enqueue(change.Registration);
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Reconnecting);
        Assert.AreEqual("RegistrationRetry", fixture.Runtime.Registration.ErrorCode);
        Assert.IsTrue(fixture.Leases.Active);
        var attempts = Volatile.Read(ref fixture.Registers);
        await UntilAsync(() => Volatile.Read(ref fixture.Registers) > attempts);
        fixture.DropRegistrations = false;
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        Assert.IsNull(fixture.Runtime.LastFailureCode);
        Assert.AreEqual(1, fixture.Persistence.Recoveries);

        // The registrar grants a shorter lifetime than requested. A later refresh loses its response.
        fixture.DropRegistrations = true;
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Reconnecting);
        var notReady = await Assert.ThrowsAsync<TelephonyException>(() => fixture.Runtime.DialAsync(
            new(LexwareProductLine.Pro, "isolated-sip", "1"), "123"));
        Assert.AreEqual("NotRegistered", notReady.Code);
        fixture.DropRegistrations = false;
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        Assert.IsGreaterThanOrEqualTo(2, states.Count(state => state.State == RegistrationState.Reconnecting));
        Assert.AreEqual(1, fixture.Persistence.Recoveries);
        Assert.AreEqual(0, fixture.Media.Created);

        await fixture.Runtime.DisconnectAsync();
        Assert.AreEqual(RegistrationState.Stopped, fixture.Runtime.Registration.State);
        Assert.IsFalse(fixture.Leases.Active);
        var stoppedAttempts = Volatile.Read(ref fixture.Registers);
        await Task.Delay(2200);
        Assert.AreEqual(stoppedAttempts, Volatile.Read(ref fixture.Registers), "Shutdown must stop registration retries.");
    }

    [TestMethod]
    public async Task PermanentRegistrationFailureRequiresExplicitRetry()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.RejectRegistration = true;
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Failed);
        var rejectedAttempts = Volatile.Read(ref fixture.Registers);
        fixture.RejectRegistration = false;
        await Task.Delay(2200);
        Assert.AreEqual(rejectedAttempts, Volatile.Read(ref fixture.Registers), "A permanent account error must not create a login retry loop.");
        Assert.AreEqual(RegistrationState.Failed, fixture.Runtime.Registration.State);
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ShutdownDuringRegistrarOutageReleasesPortAndIgnoresLateResponses(bool tcp)
    {
        await using var fixture = await Fixture.CreateAsync();
        if (tcp) await fixture.UseTcpAsync();
        fixture.DropRegistrations = true;
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Reconnecting);
        await fixture.Runtime.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(4));
        Assert.IsFalse(fixture.Leases.Active);
        Assert.AreEqual(RegistrationState.Stopped, fixture.Runtime.Registration.State);
        await fixture.ReplyToLastRegistrationAsync();
        await Task.Delay(1200);
        Assert.AreEqual(RegistrationState.Stopped, fixture.Runtime.Registration.State);
        fixture.DropRegistrations = false;
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        await fixture.Runtime.DisconnectAsync();
        Assert.AreEqual(0, fixture.Media.Created);
        if (tcp)
        {
            var probe = new TcpListener(IPAddress.Loopback, fixture.LocalPort);
            try { probe.Start(); }
            finally { probe.Stop(); }
        }
        else
        {
            using var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, fixture.LocalPort));
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ShutdownClosesRingingOrConnectedCallBeforeReleasingAccount(bool answer)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var peer = new SIPUserAgent();
        using var media = new TestMedia();
        var outgoing = peer.Call(fixture.Destination, "caller", "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.State == CallState.Ringing));
        if (answer)
        {
            await fixture.Runtime.AnswerAsync(fixture.Runtime.GetCalls().Single().Id);
            Assert.IsTrue(await outgoing.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        await fixture.Runtime.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(4));
        if (!answer) Assert.IsFalse(await outgoing.WaitAsync(TimeSpan.FromSeconds(5)));
        var call = fixture.Runtime.GetCalls().Single();
        Assert.AreEqual(CallState.Failed, call.State);
        Assert.AreEqual(CallEndReason.Interrupted, call.EndReason);
        Assert.AreEqual(answer, call.AnsweredAtUtc.HasValue);
        Assert.IsNotNull(call.EndedAtUtc);
        Assert.AreEqual(call, fixture.Persistence.Snapshots.Last());
        Assert.AreEqual(fixture.Media.Created, fixture.Media.Closed);
        Assert.IsFalse(fixture.Leases.Active);
        Assert.AreEqual(RegistrationState.Stopped, fixture.Runtime.Registration.State);
    }

    [TestMethod]
    public void IndependentHostsCannotLeaseTheSameAccountUntilItsOwnerReleasesIt()
    {
        var first = new SipAccountLeaseFactory();
        var second = new SipAccountLeaseFactory();
        var account = new SipAccountOptions { Server = "isolated.invalid", Port = 5060, Username = "test-" + Guid.NewGuid().ToString("N") };
        using (first.Acquire(account))
        {
            var conflict = Assert.Throws<TelephonyException>(() => second.Acquire(new()
            {
                Server = "ISOLATED.INVALID", Port = account.Port, Username = account.Username, Transport = SipTransport.Tcp
            }));
            Assert.AreEqual("AccountInUse", conflict.Code);
        }
        using var nextOwner = second.Acquire(account);
    }

    [TestMethod]
    public async Task RealIncomingCallRequiresAnswerRejectsSecondCallAndClosesMediaAfterRemoteBye()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var peer = new SIPUserAgent();
        using var media = new TestMedia();
        var outgoing = peer.Call(fixture.Destination, "caller", "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.State == CallState.Ringing));
        var incoming = fixture.Runtime.GetCalls().Single();
        Assert.AreEqual(CallDirection.Incoming, incoming.Direction);
        Assert.IsNotNull(fixture.Runtime.GetLineContext(incoming.Id));
        Assert.AreEqual(incoming.LocalAddress.OriginalValue, fixture.Runtime.GetLineContext(incoming.Id)!.LineId);
        Assert.AreEqual(0, fixture.Media.Created);
        Assert.IsNull(incoming.AnsweredAtUtc);
        using var second = new SIPUserAgent();
        using var secondMedia = new TestMedia();
        Assert.IsFalse(await second.Call(fixture.Destination, "second", "synthetic", secondMedia.Session, 3).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.HasCount(1, fixture.Runtime.GetCalls());
        await fixture.Runtime.AnswerAsync(incoming.Id);
        Assert.IsTrue(await outgoing.WaitAsync(TimeSpan.FromSeconds(5)));
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Connected);
        var connected = fixture.Runtime.GetCalls().Single();
        Assert.IsNotNull(connected.AnsweredAtUtc);
        Assert.IsTrue(connected.AnsweredAtUtc >= connected.StartedAtUtc);
        peer.Hangup();
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Ended);
        await UntilAsync(() => fixture.Media.Closed == fixture.Media.Created);
        Assert.AreEqual(CallEndReason.RemoteHangup, fixture.Runtime.GetCalls().Single().EndReason);
        Assert.IsTrue(fixture.Persistence.Snapshots.Select(call => call.Revision).SequenceEqual(new long[] { 0, 1, 2, 3 }));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task IncomingTcpCallCanBeEndedByRemoteBye(bool synchronousMediaCloseFails)
    {
        await using var fixture = await Fixture.CreateAsync();
        var location = new ConfigurationLocation(fixture.Root);
        var paths = new ApplicationPaths(location);
        var store = new ConfigurationStore(location, new(new WindowsUserSecretProtector()));
        var saved = await store.LoadAsync();
        await store.SaveAsync(saved.Options with { User = saved.Options.User with { LogLevel = LogLevel.Debug } }, saved);
        var logging = new RuntimeLoggingSettings(paths);
        await new ApplicationConfigurationService(store, logging).StartAsync(default);
        using var loggerFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Debug)
            .AddProvider(new SafeFileLoggerProvider(paths, new RuntimeFailureState(), logging)));
        fixture.Logger = loggerFactory.CreateLogger<SipTelephonyService>();
        await fixture.RestartAsync();
        await fixture.UseTcpAsync();
        FaultingCloseMedia? faultingMedia = null;
        if (synchronousMediaCloseFails) fixture.Media.Wrap = media => faultingMedia = new FaultingCloseMedia(media);
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var transport = new SIPTransport();
        transport.AddSIPChannel(new SIPTCPChannel(new IPEndPoint(IPAddress.Loopback, 0)));
        using var peer = new SIPUserAgent(transport, null, false);
        using var media = new TestMedia();
        var outgoing = peer.Call(fixture.Destination + ";transport=tcp", "caller", "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.State == CallState.Ringing));
        var incoming = fixture.Runtime.GetCalls().Single();
        await fixture.Runtime.AnswerAsync(incoming.Id).WaitAsync(TimeSpan.FromSeconds(8));
        Assert.IsTrue(await outgoing.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(SIPProtocolsEnum.tcp, peer.Dialogue.RemoteTarget.Protocol);
        var privateSipCallId = peer.Dialogue.CallId;
        const string privateReasonText = "synthetic private peer reason";
        if (synchronousMediaCloseFails)
        {
            // Send the SIP BYE without first closing the test peer's RTP session.
            var bye = peer.Dialogue.GetInDialogRequest(SIPMethodsEnum.BYE);
            bye.Header.Reason = $"Q.850;cause=88;text=\"{privateReasonText}\"";
            var transaction = new SIPNonInviteTransaction(transport, bye, null);
            transaction.SendRequest();
        }
        else peer.Hangup();
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Ended);
        await UntilAsync(() => fixture.Media.Closed == fixture.Media.Created);
        Assert.AreEqual(CallEndReason.RemoteHangup, fixture.Runtime.GetCalls().Single().EndReason);
        if (faultingMedia is not null) Assert.IsTrue(faultingMedia.CloseFailed);
        var logLines = File.ReadAllLines(Directory.GetFiles(paths.LogsDirectory).Single());
        var logged = logLines.Single(line => line.Contains(nameof(OperationEvent.SipIncomingCallEndedImmediately), StringComparison.Ordinal));
        Assert.Contains(synchronousMediaCloseFails ? "Q.850 88" : "kein numerischer Grundcode", logged);
        var logText = string.Join('\n', logLines);
        Assert.DoesNotContain(privateReasonText, logText);
        Assert.DoesNotContain(privateSipCallId, logText);
        Assert.IsTrue(logLines.Any(line => line.Contains(nameof(CallMediaStep.IncomingOffer), StringComparison.Ordinal)
            && line.Contains($"Call={incoming.Id:N}", StringComparison.Ordinal)));
        Assert.IsTrue(logLines.Any(line => line.Contains(nameof(CallMediaStep.IncomingAnswerAccepted), StringComparison.Ordinal)));
        Assert.IsTrue(logLines.Any(line => line.Contains(nameof(CallMediaStep.SipRequestReceived), StringComparison.Ordinal)
            && line.Contains($"SipMethod={(int)SIPMethodsEnum.BYE}", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RemoteCancelAndExplicitRejectHaveDifferentEndReasonsAndNeverCreateAudio(bool tcp)
    {
        await using var fixture = await Fixture.CreateAsync();
        if (tcp) await fixture.UseTcpAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var transport = new SIPTransport();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        transport.AddSIPChannel(tcp ? new SIPTCPChannel(bind) : new SIPUDPChannel(bind));
        var destination = tcp ? fixture.Destination + ";transport=tcp" : fixture.Destination;
        using (var peer = new SIPUserAgent(transport, null, false))
        using (var media = new TestMedia())
        {
            var ringing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            peer.ClientCallRinging += (_, _) => ringing.TrySetResult();
            var outgoing = peer.Call(destination, "caller", "synthetic", media.Session, 5);
            await ringing.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.State == CallState.Ringing));
            peer.Cancel();
            Assert.IsFalse(await outgoing.WaitAsync(TimeSpan.FromSeconds(5)));
            await UntilAsync(() => fixture.Runtime.GetCalls().Single().EndReason == CallEndReason.Missed);
        }
        using (var peer = new SIPUserAgent(transport, null, false))
        using (var media = new TestMedia())
        {
            var reply = new TaskCompletionSource<SIPResponseStatusCodesEnum>(TaskCreationOptions.RunContinuationsAsynchronously);
            peer.ClientCallFailed += (_, _, response) => { if (response is not null) reply.TrySetResult(response.Status); };
            var outgoing = peer.Call(destination, "caller", "synthetic", media.Session, 5);
            await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.State == CallState.Ringing));
            await fixture.Runtime.RejectAsync(fixture.Runtime.GetCalls().Single(call => call.State == CallState.Ringing).Id);
            Assert.AreEqual(SIPResponseStatusCodesEnum.Decline, await reply.Task.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.IsFalse(await outgoing.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.IsTrue(fixture.Runtime.GetCalls().Any(call => call.EndReason == CallEndReason.Rejected));
        }
        Assert.AreEqual(0, fixture.Media.Created);
    }

    [TestMethod]
    public async Task IncomingRingingIsPublishedWhileHistoryWriteIsPending()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        var saving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completeSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ringing = new TaskCompletionSource<CallSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Runtime.CallChanged += (_, change) =>
        {
            if (change.Call.State == CallState.Ringing) ringing.TrySetResult(change.Call);
        };
        fixture.Persistence.BeforeSave = async token =>
        {
            saving.TrySetResult();
            await completeSave.Task.WaitAsync(token);
        };
        using var transport = new SIPTransport();
        transport.AddSIPChannel(new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0)));
        using var peer = new SIPUserAgent(transport, null, false);
        using var media = new TestMedia();
        var outgoing = peer.Call(fixture.Destination, "caller", "synthetic", media.Session, 8);
        try
        {
            await saving.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.AreEqual(await ringing.Task.WaitAsync(TimeSpan.FromSeconds(3)), fixture.Runtime.GetCalls().Single());
            Assert.IsEmpty(fixture.Persistence.Snapshots);
        }
        finally { completeSave.TrySetResult(); }
        await fixture.Runtime.RejectAsync(fixture.Runtime.GetCalls().Single().Id);
        Assert.IsFalse(await outgoing.WaitAsync(TimeSpan.FromSeconds(3)));
        CollectionAssert.AreEqual(new[] { CallState.Created, CallState.Ringing, CallState.Ended },
            fixture.Persistence.Snapshots.Select(snapshot => snapshot.State).ToArray());
    }

    [TestMethod]
    public async Task TlsRegistrationReportsHandshakeFailureAndAllowsUdpReconnect()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var plainListener = new TcpListener(IPAddress.Loopback, 0);
        plainListener.Start();
        var udpSettings = await fixture.UseTlsAsync(((IPEndPoint)plainListener.LocalEndpoint).Port);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await fixture.Runtime.ConnectAsync(deadline.Token);
        using (var client = await plainListener.AcceptTcpClientAsync(deadline.Token))
        {
            var stream = client.GetStream();
            var clientHello = new byte[1];
            await stream.ReadExactlyAsync(clientHello, deadline.Token);
            Assert.AreEqual((byte)22, clientHello[0]);
            await stream.WriteAsync("SIP/2.0 400 Bad Request\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), deadline.Token);
            await UntilAsync(() => fixture.Runtime.Registration.ErrorCode == "TlsHandshakeFailed");
            Assert.AreEqual(RegistrationState.Reconnecting, fixture.Runtime.Registration.State);
        }

        await fixture.Runtime.DisconnectAsync(deadline.Token);
        await fixture.RestoreSettingsAsync(udpSettings);
        await fixture.Runtime.ConnectAsync(deadline.Token);
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        Assert.IsNull(fixture.Runtime.Registration.ErrorCode);
    }

    [TestMethod]
    public async Task FailedRegistrationAndPortConflictsReleaseOwnershipAndCanBeRetried()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.RejectRegistration = true;
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Failed);
        Assert.AreEqual("RegistrationFailed", fixture.Runtime.Registration.ErrorCode);
        fixture.RejectRegistration = false;
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        await fixture.Runtime.DisconnectAsync();
        using (var blocker = new UdpClient(new IPEndPoint(IPAddress.Loopback, fixture.LocalPort)))
        {
            await Assert.ThrowsAsync<TelephonyException>(() => fixture.Runtime.ConnectAsync());
            Assert.AreEqual(RegistrationState.Failed, fixture.Runtime.Registration.State);
        }
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        Assert.IsTrue(fixture.Leases.Active);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var peer = new SIPUserAgent(fixture.RegistrarTransport, null, false);
            using var media = new TestMedia();
            var outgoing = peer.Call(fixture.Destination, "caller", "synthetic", media.Session, 5);
            await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.State == CallState.Ringing));
            var incoming = fixture.Runtime.GetCalls().Single(call => call.State == CallState.Ringing);
            await fixture.Runtime.RejectAsync(incoming.Id);
            Assert.IsFalse(await outgoing.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        Assert.HasCount(2, fixture.Runtime.GetCalls().Where(call => call.EndReason == CallEndReason.Rejected).ToArray());
        await fixture.Runtime.DisconnectAsync();
        Assert.IsFalse(fixture.Leases.Active);
    }

    [TestMethod]
    public async Task AudioUnavailableFailsExplicitlyAndDoesNotPretendTheCallConnected()
    {
        await using var fixture = await Fixture.CreateAsync(unavailableAudio: true);
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-sip", "1");
        var id = await fixture.Runtime.DialAsync(company, "123");
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Failed);
        Assert.AreEqual(id, fixture.Runtime.GetCalls().Single().Id);
        Assert.AreEqual("AudioUnavailable", fixture.Runtime.LastFailureCode);
        Assert.IsNull(fixture.Runtime.GetCalls().Single().AnsweredAtUtc);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.IsTrue(condition(), "Timed out waiting for an observed SIP state.");
    }

    [TestMethod]
    public async Task RealOutgoingCallSupportsConfirmedHoldResumeAndBidirectionalRtpDtmf()
    {
        var ringtone = new RingtoneDouble();
        await using var fixture = await Fixture.CreateAsync(false, ringtone);
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var peerTransport = new SIPTransport();
        var peerChannel = new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0));
        peerTransport.AddSIPChannel(peerChannel);
        using var peer = new SIPUserAgent(peerTransport, null, true);
        using var peerMedia = new TestMedia();
        var peerDigits = new ConcurrentQueue<byte>();
        var localDigits = new ConcurrentQueue<DtmfReceivedEventArgs>();
        peer.OnDtmfTone += (tone, _) => peerDigits.Enqueue(tone);
        fixture.Runtime.DtmfReceived += (_, tone) => localDigits.Enqueue(tone);
        var allowAnswer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialInvite = new TaskCompletionSource<SIPRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        peer.OnIncomingCall += async (agent, request) =>
        {
            initialInvite.TrySetResult(request);
            var incoming = agent.AcceptCall(request);
            incoming.Progress(SIPResponseStatusCodesEnum.Ringing, null, null, null, null);
            await allowAnswer.Task;
            await agent.Answer(incoming, peerMedia.Session);
        };
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-sip", "1");
        var id = await fixture.Runtime.DialAsync(company, "sip:peer@127.0.0.1:" + peerChannel.Port);
        try { await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Ringing); }
        finally { allowAnswer.TrySetResult(); }
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Connected);
        var invite = await initialInvite.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsFalse(string.IsNullOrWhiteSpace(invite.Body));
        Assert.AreEqual("application/sdp", invite.Header.ContentType);
        Assert.AreEqual(company, fixture.Runtime.GetCalls().Single().Company);
        await fixture.Runtime.HoldAsync(id);
        Assert.AreEqual(CallState.Held, fixture.Runtime.GetCalls().Single().State);
        await fixture.Runtime.ResumeAsync(id);
        Assert.AreEqual(CallState.Connected, fixture.Runtime.GetCalls().Single().State);
        await fixture.Runtime.SendDtmfAsync(id, '#');
        await UntilAsync(() => peerDigits.Contains((byte)11));
        await peer.SendDtmf(5);
        await UntilAsync(() => localDigits.Any(tone => tone.CallId == id && tone.Digit == '5'));
        Assert.AreEqual(1, localDigits.Count(tone => tone.Digit == '5'));
        await fixture.Runtime.HangUpAsync(id);
        Assert.AreEqual(CallState.Ended, fixture.Runtime.GetCalls().Single().State);
        Assert.AreEqual(CallEndReason.Completed, fixture.Runtime.GetCalls().Single().EndReason);
        await UntilAsync(() => fixture.Media.Created == fixture.Media.Closed);
        Assert.AreEqual(0, ringtone.Starts);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SipInfoSendsDigitsInDialogAndReportsRejection(bool tcp)
    {
        await using var fixture = await Fixture.CreateAsync(false, null, dtmfMethod: SipDtmfMethod.SipInfo);
        var feedback = new TestDtmfFeedback();
        fixture.Media.Wrap = media =>
        {
            ((TestMedia)media).ConversationAudio = feedback;
            return media;
        };
        if (tcp) await fixture.UseTcpAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var transport = new SIPTransport();
        var endpoint = new IPEndPoint(IPAddress.Loopback, 0);
        SIPChannel channel = tcp ? new SIPTCPChannel(endpoint) : new SIPUDPChannel(endpoint);
        transport.AddSIPChannel(channel);
        using var peer = new SIPUserAgent(transport, null, false);
        using var media = new TestMedia();
        var requests = new ConcurrentQueue<SIPRequest>();
        var feedbackOnArrival = new ConcurrentQueue<char[]>();
        transport.SIPTransportRequestReceived += (_, _, request) =>
        {
            if (request.Method != SIPMethodsEnum.INFO) return Task.CompletedTask;
            feedbackOnArrival.Enqueue(feedback.Digits.ToArray());
            requests.Enqueue(request);
            var status = requests.Count == 1 ? SIPResponseStatusCodesEnum.Ok : SIPResponseStatusCodesEnum.UnsupportedMediaType;
            var transaction = new SIPNonInviteTransaction(transport, request, null);
            transaction.SendResponse(SIPResponse.GetResponse(request, status, null));
            return Task.CompletedTask;
        };
        peer.OnIncomingCall += async (agent, request) => await agent.Answer(agent.AcceptCall(request), media.Session);
        var id = await fixture.Runtime.DialAsync(new CompanyKey(LexwareProductLine.Pro, "isolated-sip", "1"),
            $"sip:peer@127.0.0.1:{channel.Port};transport={(tcp ? "tcp" : "udp")}");
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Connected);

        await fixture.Runtime.SendDtmfAsync(id, '#');
        var rejection = await Assert.ThrowsExactlyAsync<TelephonyException>(() => fixture.Runtime.SendDtmfAsync(id, 'a'));
        Assert.AreEqual("DtmfInfoRejected", rejection.Code);
        var info = requests.ToArray();
        Assert.HasCount(2, info);
        var played = feedbackOnArrival.ToArray();
        CollectionAssert.AreEqual(new[] { '#' }, played[0]);
        CollectionAssert.AreEqual(new[] { '#', 'A' }, played[1]);
        Assert.AreEqual(peer.Dialogue.CallId, info[0].Header.CallId);
        Assert.AreEqual(peer.Dialogue.LocalTag, info[0].Header.To.ToTag);
        Assert.AreEqual(peer.Dialogue.RemoteTag, info[0].Header.From.FromTag);
        Assert.AreEqual("application/dtmf-relay", info[0].Header.ContentType);
        Assert.AreEqual("Signal=#\r\nDuration=250\r\n", info[0].Body);
        Assert.AreEqual("Signal=A\r\nDuration=250\r\n", info[1].Body);
        Assert.AreEqual(info[0].Header.CSeq + 1, info[1].Header.CSeq);
        await fixture.Runtime.HangUpAsync(id);
    }

    [TestMethod]
    public async Task RtpDtmfUsesSipInfoWhenPeerDoesNotOfferTelephoneEvent()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var transport = new SIPTransport();
        var channel = new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0));
        transport.AddSIPChannel(channel);
        using var peer = new SIPUserAgent(transport, null, false);
        using var media = new NoTelephoneEventAnswer();
        var info = new TaskCompletionSource<SIPRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.SIPTransportRequestReceived += (_, _, request) =>
        {
            if (request.Method == SIPMethodsEnum.INFO)
            {
                info.TrySetResult(request);
                var transaction = new SIPNonInviteTransaction(transport, request, null);
                transaction.SendResponse(SIPResponse.GetResponse(request, SIPResponseStatusCodesEnum.Ok, null));
            }
            return Task.CompletedTask;
        };
        peer.OnIncomingCall += async (agent, request) => await agent.Answer(agent.AcceptCall(request), media);
        var id = await fixture.Runtime.DialAsync(new CompanyKey(LexwareProductLine.Pro, "isolated-sip", "1"),
            $"sip:peer@127.0.0.1:{channel.Port}");
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Connected);

        await fixture.Runtime.SendDtmfAsync(id, '5');
        var delivered = await info.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual("Signal=5\r\nDuration=250\r\n", delivered.Body);
        await fixture.Runtime.HangUpAsync(id);
    }

    private sealed class NoTelephoneEventAnswer() : VoIPMediaSession(
        format => format.Codec == SIPSorceryMedia.Abstractions.AudioCodecsEnum.PCMA, noDtmfSupport: true)
    {
        public override SDP CreateAnswer(IPAddress connectionAddress)
        {
            var answer = base.CreateAnswer(connectionAddress);
            foreach (var audio in answer.Media.Where(media => media.Media == SDPMediaTypesEnum.audio))
            foreach (var format in audio.MediaFormats.Values.Where(format => format.Name() == SDP.TELEPHONE_EVENT_ATTRIBUTE).ToArray())
                audio.MediaFormats.Remove(format.ID);
            return answer;
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "wawi-sip-" + Guid.NewGuid().ToString("N"));
        internal string Root => _root;
        private readonly SIPTransport _registrar = new();
        internal SIPTransport RegistrarTransport => _registrar;
        internal SipTelephonyService Runtime = null!;
        internal readonly MemoryPersistence Persistence = new();
        internal readonly MediaFactory Media = new();
        internal readonly LeaseFactory Leases = new();
        internal int LocalPort;
        internal int Registers;
        internal int Unregisters;
        internal int LastRegistrationPort;
        internal volatile bool RejectRegistration;
        internal volatile bool DropRegistrations;
        private SIPRequest? _lastRegistration;
        internal SIPProtocolsEnum LastContactProtocol;
        private ConfigurationStore _settings = null!;
        private ApplicationConfigurationService _configuration = null!;
        internal ApplicationConfigurationService Configuration => _configuration;
        private bool _unavailableAudio;
        private IIncomingRingtone? _ringtone;
        internal string Destination => "sip:workstation@127.0.0.1:" + LocalPort;
        internal string PendingDirectory => Path.Combine(_root, "sip-pending");

        internal static Task<Fixture> CreateAsync(bool unavailableAudio = false) => CreateAsync(unavailableAudio, null);

        // Most scenarios use a direct SIPUserAgent peer. Source filtering has dedicated tests with the production default.
        internal static async Task<Fixture> CreateAsync(bool unavailableAudio, IIncomingRingtone? ringtone, int ringVolume = 35,
            SipDtmfMethod dtmfMethod = SipDtmfMethod.Rtp, bool acceptInvitesFromAnySource = true)
        {
            var fixture = new Fixture();
            var channel = new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0));
            fixture._registrar.AddSIPChannel(channel);
            fixture._registrar.SIPTransportRequestReceived += async (_, remote, request) =>
            {
                if (request.Method != SIPMethodsEnum.REGISTER) return;
                Volatile.Write(ref fixture._lastRegistration, request);
                fixture.LastRegistrationPort = remote.Port;
                fixture.LastContactProtocol = request.Header.Contact[0].ContactURI.Protocol;
                if (request.Header.Expires == 0) Interlocked.Increment(ref fixture.Unregisters); else Interlocked.Increment(ref fixture.Registers);
                if (!fixture.DropRegistrations) await fixture.ReplyAsync(request);
            };
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) fixture.LocalPort = ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
            var protector = new WindowsUserSecretProtector();
            var settings = new ConfigurationStore(new ConfigurationLocation(fixture._root), new ApplicationOptionsValidator(protector), null);
            fixture._settings = settings;
            await settings.SaveAsync(new()
            {
                Devices = ringtone is null ? new() : new() { RingDeviceId = "ring", RingVolumePercent = ringVolume, PlaybackDeviceId = "conversation" },
                SipAccount = new()
                {
                    Server = "127.0.0.1", Port = channel.Port, Username = "workstation",
                    Password = protector.Protect("isolated-secret", SipAccountOptions.PasswordPurpose),
                    Connection = new() { BindAddress = "127.0.0.1", LocalPort = fixture.LocalPort, RegistrationTimeoutSeconds = 1,
                        RetryIntervalSeconds = 1, RingTimeoutSeconds = 5, DtmfMethod = dtmfMethod,
                        AcceptInvitesFromAnySource = acceptInvitesFromAnySource }
                }
            });
            fixture._unavailableAudio = unavailableAudio;
            fixture._ringtone = ringtone;
            fixture._configuration = new(settings);
            await fixture._configuration.StartAsync(CancellationToken.None);
            fixture.CreateRuntime();
            return fixture;
        }
        internal ISipTransportFactory Transports { get; set; } = new SipTransportFactory();
        internal TimeProvider Clock { get; set; } = TimeProvider.System;
        internal ILogger<SipTelephonyService> Logger { get; set; } = NullLogger<SipTelephonyService>.Instance;

        private void CreateRuntime()
        {
            var protector = new WindowsUserSecretProtector();
            Runtime = new(_settings, protector, Transports, Leases,
                _unavailableAudio ? new UnavailableSipMediaSessionFactory() : Media, Persistence,
                new CallStateSessionFactory(), Clock, Logger,
                new ProtectedSipCallOutbox(new ApplicationPaths(new ConfigurationLocation(_root)), protector, new("test", "Pro")),
                new OriginProvider(Persistence), _configuration, _ringtone, new WawiCallPro.Core.PhoneNumbers.LibPhoneNumberParser());
        }
        internal async Task SetIncomingCallsAsync(IncomingCallSettings rule)
        {
            var saved = await _settings.LoadAsync();
            await _settings.SaveAsync(saved.Options with { IncomingCalls = rule }, saved);
        }
        internal async Task SetRecordingAutoSaveAsync(bool enabled)
        {
            var saved = await _settings.LoadAsync();
            await _settings.SaveAsync(saved.Options with { Devices = saved.Options.Devices with { SaveRecordingOnCallEnd = enabled } }, saved);
        }
        internal async Task SetRecordingReceiveSourceAsync(RecordingReceiveSource source)
        {
            var saved = await _settings.LoadAsync();
            await _settings.SaveAsync(saved.Options with { Devices = saved.Options.Devices with { RecordingReceiveSource = source } }, saved);
        }
        internal async Task SetRingtoneOutputAsync(string deviceId, int volume)
        {
            var saved = await _settings.LoadAsync();
            await _settings.SaveAsync(saved.Options with
            {
                Devices = saved.Options.Devices with { RingDeviceId = deviceId, RingVolumePercent = volume }
            }, saved);
        }
        internal async Task SetAutomaticRecordingAsync(bool enabled)
        {
            var saved = await _settings.LoadAsync();
            await _settings.SaveAsync(saved.Options with
            {
                Devices = saved.Options.Devices with { RecordConnectedCallsAutomatically = enabled }
            }, saved);
        }

        internal async Task RestartAsync()
        {
            await Runtime.DisposeAsync();
            CreateRuntime();
        }
        internal Task ReplyToLastRegistrationAsync() => ReplyAsync(Volatile.Read(ref _lastRegistration)!);

        internal string? LastRegisteredUsername => Volatile.Read(ref _lastRegistration)?.Header.From.FromURI.User;

        internal async Task SetKeepAliveAsync(int seconds)
        {
            var snapshot = await _settings.LoadAsync();
            var account = snapshot.Options.SipAccount!;
            var selected = snapshot.Options.ActiveSipProfileId!.Value;
            var profiles = SipProfileCatalog.Read(snapshot.Options).Select(profile =>
                profile.Id == selected ? profile with
                {
                    Account = new()
                    {
                        Server = account.Server, Port = account.Port, Username = account.Username, Password = account.Password,
                        Transport = account.Transport, Connection = account.Connection with { KeepAliveIntervalSeconds = seconds }
                    }
                } : profile);
            await _settings.SaveAsync(SipProfileCatalog.Select(snapshot.Options,
                [.. profiles], selected), snapshot);
        }

        internal async Task SelectProfileAsync(Guid selected, Guid first, Guid second)
        {
            var snapshot = await _settings.LoadAsync();
            var account = snapshot.Options.SipAccount!;
            var profiles = snapshot.Options.SipProfiles.IsEmpty
                ? System.Collections.Immutable.ImmutableArray.Create(new SipAccountProfile(first, "First", account),
                    new SipAccountProfile(second, "Second", new SipAccountOptions
                    {
                        Server = account.Server, Port = account.Port, Username = "second-user", Password = account.Password, Transport = account.Transport,
                        Connection = account.Connection
                    }))
                : SipProfileCatalog.Read(snapshot.Options);
            await _settings.SaveAsync(SipProfileCatalog.Select(snapshot.Options, profiles, selected), snapshot);
        }

        private async Task ReplyAsync(SIPRequest request)
        {
            var response = SIPResponse.GetResponse(request, RejectRegistration ? SIPResponseStatusCodesEnum.Forbidden : SIPResponseStatusCodesEnum.Ok, null);
            response.Header.Contact = request.Header.Contact;
            response.Header.Expires = request.Header.Expires == 0 ? 0 : 10;
            response.Header.Contact[0].Expires = response.Header.Expires;
            await _registrar.SendResponseAsync(response);
        }
        internal async Task UseTcpAsync()
        {
            var snapshot = await _settings.LoadAsync();
            var account = snapshot.Options.SipAccount!;
            var channel = new SIPTCPChannel(new IPEndPoint(IPAddress.Loopback, 0));
            _registrar.AddSIPChannel(channel);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(); LocalPort = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
            await _settings.SaveAsync(snapshot.Options with { SipAccount = new() { Server = account.Server, Port = channel.Port,
                Username = account.Username, Password = account.Password, Transport = SipTransport.Tcp,
                Connection = account.Connection with { LocalPort = LocalPort } } }, snapshot);
        }
        internal async Task<ApplicationOptions> UseTlsAsync(int port)
        {
            var snapshot = await _settings.LoadAsync();
            var account = snapshot.Options.SipAccount!;
            await _settings.SaveAsync(snapshot.Options with
            {
                SipAccount = new()
                {
                    Server = account.Server, Port = port, Username = account.Username, Password = account.Password,
                    AuthenticationUsername = account.AuthenticationUsername, Transport = SipTransport.Tls,
                    Connection = account.Connection
                }
            }, snapshot);
            return snapshot.Options;
        }
        internal async Task RestoreSettingsAsync(ApplicationOptions options)
        {
            var snapshot = await _settings.LoadAsync();
            await _settings.SaveAsync(options, snapshot);
        }
        public async ValueTask DisposeAsync()
        {
            try { await Runtime.DisposeAsync(); }
            finally { _registrar.Shutdown(); if (Directory.Exists(_root)) Directory.Delete(_root, true); }
        }
    }

    [TestMethod]
    public async Task RealBlindTransferPreservesRejectedCallAndRecordsAcceptedHandoff()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        using var peerTransport = new SIPTransport();
        var channel = new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0));
        peerTransport.AddSIPChannel(channel);
        using var peer = new SIPUserAgent(peerTransport, null, true);
        using var peerMedia = new TestMedia();
        peer.OnIncomingCall += async (agent, request) => await agent.Answer(agent.AcceptCall(request), peerMedia.Session);
        var id = await fixture.Runtime.DialAsync(new(LexwareProductLine.Pro, "isolated-sip", "1"), "sip:peer@127.0.0.1:" + channel.Port);
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Connected);
        var rejection = await Assert.ThrowsAsync<TelephonyException>(() => fixture.Runtime.TransferAsync(id, "123"));
        Assert.AreEqual("TransferRejected", rejection.Code);
        Assert.AreEqual(CallState.Connected, fixture.Runtime.GetCalls().Single().State);
        using var targetTransport = new SIPTransport();
        var targetChannel = new SIPUDPChannel(new IPEndPoint(IPAddress.Loopback, 0));
        targetTransport.AddSIPChannel(targetChannel);
        using var target = new SIPUserAgent(targetTransport, null, true);
        using var targetMedia = new TestMedia();
        target.OnIncomingCall += async (agent, request) => await agent.Answer(agent.AcceptCall(request), targetMedia.Session);
        peer.OnTransferRequested += (_, _) => true;
        await fixture.Runtime.TransferAsync(id, "sip:target@127.0.0.1:" + targetChannel.Port);
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Ended);
        Assert.AreEqual(CallEndReason.Transferred, fixture.Runtime.GetCalls().Single().EndReason);
        await UntilAsync(() => target.IsCallActive);
        target.Hangup();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DatabaseRecoveryDeliversEveryRevisionAfterCallEndedWithoutAnotherSipEvent(bool failFromStart)
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Persistence.CapturedOrigin = new(Guid.NewGuid(), "isolated-machine", "isolated-user");
        var changes = new ConcurrentQueue<CallSnapshot>();
        fixture.Runtime.CallChanged += (_, change) => changes.Enqueue(change.Call);
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        fixture.Persistence.Unavailable = failFromStart;
        using var peer = new SIPUserAgent();
        using var media = new TestMedia();
        var outgoing = peer.Call(fixture.Destination, "caller", "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.State == CallState.Ringing));
        var call = fixture.Runtime.GetCalls().Single();
        fixture.Persistence.Unavailable = true;
        await fixture.Runtime.AnswerAsync(call.Id);
        Assert.IsTrue(await outgoing.WaitAsync(TimeSpan.FromSeconds(5)));
        peer.Hangup();
        await UntilAsync(() => fixture.Runtime.GetCalls().Single().State == CallState.Ended);
        await UntilAsync(() => fixture.Media.Closed == fixture.Media.Created);
        Assert.AreEqual("CallStorageUnavailable", fixture.Runtime.LastFailureCode);
        var ended = fixture.Runtime.GetCalls().Single();
        Assert.IsNotNull(ended.AnsweredAtUtc);
        Assert.IsNotNull(ended.EndedAtUtc);
        Assert.IsTrue(ended.EndedAtUtc >= ended.AnsweredAtUtc);

        fixture.Persistence.Unavailable = false;
        await UntilAsync(() => fixture.Persistence.Snapshots.Count == 4 && fixture.Runtime.LastFailureCode is null);

        var saved = fixture.Persistence.Snapshots.ToArray();
        CollectionAssert.AreEqual(new long[] { 0, 1, 2, 3 }, saved.Select(snapshot => snapshot.Revision).ToArray());
        Assert.IsTrue(saved.All(snapshot => snapshot.Id == call.Id));
        Assert.AreEqual(ended with { Origin = fixture.Persistence.CapturedOrigin }, saved[^1]);
        Assert.AreEqual(saved[^1], fixture.Runtime.GetCalls().Single());
        Assert.AreEqual(saved[^1], changes.Last());
        Assert.AreEqual(CallEndReason.RemoteHangup, saved[^1].EndReason);
        Assert.AreEqual(RegistrationState.Registered, fixture.Runtime.Registration.State);
    }

    [TestMethod]
    public async Task DisconnectRetainsFailedWritesAndRetriesWhileUnregisteredButDisposalStopsRetrying()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        fixture.Persistence.Unavailable = true;
        using var peer = new SIPUserAgent();
        using var media = new TestMedia();
        var outgoing = peer.Call(fixture.Destination, "caller", "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.State == CallState.Ringing));
        await fixture.Runtime.DisconnectAsync();
        Assert.IsFalse(await outgoing.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(RegistrationState.Stopped, fixture.Runtime.Registration.State);
        Assert.AreEqual("CallStorageUnavailable", fixture.Runtime.LastFailureCode);
        fixture.Persistence.Unavailable = false;
        await UntilAsync(() => fixture.Persistence.Snapshots.Count == 3 && fixture.Runtime.LastFailureCode is null);
        Assert.AreEqual(CallEndReason.Interrupted, fixture.Persistence.Snapshots.Last().EndReason);
        CollectionAssert.AreEqual(new long[] { 0, 1, 2 }, fixture.Persistence.Snapshots.Select(snapshot => snapshot.Revision).ToArray());
        await fixture.Runtime.DisposeAsync();
        var attempts = Volatile.Read(ref fixture.Persistence.Attempts);
        await Task.Delay(1200);
        Assert.AreEqual(attempts, Volatile.Read(ref fixture.Persistence.Attempts));
    }

    [TestMethod]
    public async Task RestartDeliversProtectedPendingStatesBeforeRecoveryAndBlocksRegistrationDuringOutage()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Persistence.CapturedOrigin = new(Guid.NewGuid(), "original-machine", "original-user");
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        fixture.Persistence.Unavailable = true;
        using var peer = new SIPUserAgent();
        using var media = new TestMedia();
        var outgoing = peer.Call(fixture.Destination, "caller", "synthetic", media.Session, 5);
        await UntilAsync(() => fixture.Runtime.GetCalls().Any(call => call.State == CallState.Ringing));
        var call = fixture.Runtime.GetCalls().Single();
        await fixture.RestartAsync();
        Assert.IsFalse(await outgoing.WaitAsync(TimeSpan.FromSeconds(5)));
        var registrations = fixture.Registers;
        await Assert.ThrowsAsync<TelephonyException>(() => fixture.Runtime.ConnectAsync());
        Assert.AreEqual(registrations, fixture.Registers);
        Assert.AreEqual(1, fixture.Persistence.Recoveries);
        fixture.Persistence.Unavailable = false;
        await fixture.Runtime.ConnectAsync();
        await UntilAsync(() => fixture.Runtime.Registration.State == RegistrationState.Registered);
        CollectionAssert.AreEqual(new long[] { 0, 1, 2 }, fixture.Persistence.Snapshots.Select(snapshot => snapshot.Revision).ToArray());
        Assert.IsTrue(fixture.Persistence.Snapshots.All(snapshot => snapshot.Id == call.Id && snapshot.Origin == call.Origin));
        Assert.AreEqual(CallEndReason.Interrupted, fixture.Persistence.Snapshots.Last().EndReason);
        Assert.AreEqual(2, fixture.Persistence.Recoveries);
    }

    private sealed class OriginProvider(MemoryPersistence persistence) : ICallOriginProvider
    {
        private readonly CallOrigin _fallback = new(Guid.NewGuid(), "isolated-machine", "isolated-user");
        public Task<CallOrigin> CaptureAsync(CancellationToken cancellationToken = default) => Task.FromResult(persistence.CapturedOrigin ?? _fallback);
    }

    private sealed class MemoryPersistence : ISipCallPersistence
    {
        internal readonly ConcurrentQueue<CallSnapshot> Snapshots = new();
        internal int Recoveries;
        internal volatile bool Unavailable;
        internal Func<CallSnapshot, bool>? Reject;
        internal Func<CancellationToken, Task>? BeforeSave;
        internal int Attempts;
        internal WawiCallPro.Interfaces.History.CallOrigin? CapturedOrigin;
        public async Task<CallSnapshot> SaveAsync(CallSnapshot snapshot, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Attempts);
            if (BeforeSave is { } beforeSave) await beforeSave(cancellationToken);
            if (Unavailable) throw new IOException("Isolated database outage.");
            if (Reject?.Invoke(snapshot) == true) throw new ArgumentException("Isolated permanent rejection.");
            var saved = snapshot with { Origin = CapturedOrigin ?? snapshot.Origin };
            Snapshots.Enqueue(saved); return saved;
        }
        public Task RecoverAsync(CancellationToken cancellationToken = default) { Recoveries++; return Task.CompletedTask; }
    }
    private sealed class LeaseFactory : ISipAccountLeaseFactory
    {
        internal bool Active;
        public IDisposable Acquire(SipAccountOptions account) { Assert.IsFalse(Active); Active = true; return new Lease(this); }
        private sealed class Lease(LeaseFactory owner) : IDisposable { public void Dispose() => owner.Active = false; }
    }
    private sealed class MediaFactory : ISipMediaSessionFactory, ISipConferenceMediaFactory
    {
        internal Func<ISipMediaSession, ISipMediaSession>? Wrap;
        internal int Created;
        internal int Closed;
        internal int ConferencesCreated;
        internal int ConferencesClosed;
        internal bool FailConference;
        internal bool LastRecordingAutoSave;
        internal RecordingReceiveSource LastRecordingReceiveSource;
        public ISipMediaSession Create(SipAccountOptions account, AudioDeviceSettings devices)
        {
            LastRecordingAutoSave = devices.SaveRecordingOnCallEnd;
            LastRecordingReceiveSource = devices.RecordingReceiveSource;
            Interlocked.Increment(ref Created);
            var media = new TestMedia(() => Interlocked.Increment(ref Closed));
            return Wrap?.Invoke(media) ?? media;
        }
        public Task<IAsyncDisposable> JoinAsync(ISipMediaSession first, ISipMediaSession second)
        {
            if (FailConference) throw new TelephonyException("ConferenceAudioUnavailable");
            Assert.AreNotSame(first.Session, second.Session);
            Interlocked.Increment(ref ConferencesCreated);
            return Task.FromResult<IAsyncDisposable>(new TestConference(this));
        }

        private sealed class TestConference(MediaFactory factory) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                Interlocked.Increment(ref factory.ConferencesClosed);
                return ValueTask.CompletedTask;
            }
        }
    }
    private sealed class TestMedia(Action? closed = null) : ISipMediaSession, IDisposable
    {
        private readonly VoIPMediaSession _session = new(format => format.Codec is SIPSorceryMedia.Abstractions.AudioCodecsEnum.PCMA or SIPSorceryMedia.Abstractions.AudioCodecsEnum.PCMU);
        private int _disposed;
        public IMediaSession Session => _session;
        public ISipConversationAudio? ConversationAudio { get; set; }
        public void ApplyPlaybackSettings() { }
        public void Dispose() { if (Interlocked.Exchange(ref _disposed, 1) == 0) { _session.Close("test"); closed?.Invoke(); } }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    private sealed class TestDtmfFeedback : ISipConversationAudio
    {
        internal ConcurrentQueue<char> Digits { get; } = new();
        public ConversationAudioSnapshot GetAudio() => new(100, false, 0, 0);
        public void SetPlaybackVolume(int percent) { }
        public void SetMicrophoneVolume(int percent) { }
        public void SetMicrophoneMuted(bool muted) { }
        public Task PlayDtmfFeedbackAsync(char digit, CancellationToken token)
        {
            Digits.Enqueue(digit);
            return Task.CompletedTask;
        }
    }

    private sealed class FaultingCloseMedia(ISipMediaSession inner) : ISipMediaSession
    {
        private readonly FaultingCloseSession _session = new();
        internal bool CloseFailed => _session.CloseFailed;
        public IMediaSession Session => _session;
        public void ApplyPlaybackSettings() { }
        public ValueTask DisposeAsync()
        {
            _session.Close("test disposal");
            return inner.DisposeAsync();
        }
    }

    private sealed class FaultingCloseSession()
        : VoIPMediaSession(format => format.Codec is SIPSorceryMedia.Abstractions.AudioCodecsEnum.PCMA or SIPSorceryMedia.Abstractions.AudioCodecsEnum.PCMU)
    {
        internal volatile bool CloseFailed;
        public override void Close(string reason)
        {
            if (reason == "normal")
            {
                CloseFailed = true;
                throw new IOException("Isolated synchronous media close failure.");
            }
            base.Close(reason);
        }
    }
}
