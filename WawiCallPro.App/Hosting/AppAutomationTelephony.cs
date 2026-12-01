using System.Collections.Immutable;
using Microsoft.Extensions.Hosting;
using SIPSorcery.SIP;
using WawiCallPro.Automation;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Telephony;
using WawiCallPro.Utilities.Licensing;
using WawiCallPro.Utilities.Plugins;
using CallSnapshot = WawiCallPro.Interfaces.Telephony.CallSnapshot;

namespace WawiCallPro.App.Hosting;

/// <summary>Windowless automation adapter for the exact service used by the UI. No SIP account is opened by construction or startup.</summary>
internal sealed class AppAutomationTelephony(ITelephonyService phone, ITelephonyConnection connection, AppAutomationState state)
    : IAutomationTelephony, IHostedService
{
    private bool _stopping;
    public Task StartAsync(CancellationToken token) { token.ThrowIfCancellationRequested(); state.Telephony = phone; return Task.CompletedTask; }
    public async Task StopAsync(CancellationToken token)
    {
        _stopping = true;
        if (phone.Registration.State != RegistrationState.Stopped || phone.GetCalls().Any(AppTelephonyService.IsActive))
            await connection.DisconnectAsync(token).ConfigureAwait(false);
    }
    public async Task ConnectAsync(CancellationToken token)
    {
        await SafeAsync(async () =>
        {
            Check();
            var registered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Observe(RegistrationSnapshot value)
            {
                if (value.State == RegistrationState.Registered) registered.TrySetResult(true);
                else if (value.State == RegistrationState.Failed) registered.TrySetResult(false);
            }
            void Changed(object? sender, RegistrationChangedEventArgs args) => Observe(args.Registration);
            phone.RegistrationChanged += Changed;
            try
            {
                await connection.ConnectAsync(token).ConfigureAwait(false);
                Observe(phone.Registration);
                if (phone.Registration.State == RegistrationState.Stopped) throw new AutomationFault(AutomationFailure.NotReady);
                if (!await registered.Task.WaitAsync(token).ConfigureAwait(false)) throw new AutomationFault(AutomationFailure.NotReady);
                return true;
            }
            finally { phone.RegistrationChanged -= Changed; }
        }).ConfigureAwait(false);
    }
    public Task<Guid> DialAsync(CompanyKey company, string destination, CancellationToken token) => SafeAsync(async () =>
    {
        Check();
        return await phone.DialAsync(company, destination, token).ConfigureAwait(false);
    });
    public Task DisconnectAsync(CancellationToken token) => SafeAsync(async () =>
    {
        Check();
        if (connection is not IIdleTelephonyDisconnect idle) throw new AutomationFault(AutomationFailure.NotSupported);
        await idle.DisconnectWhenIdleAsync(token).ConfigureAwait(false);
        return true;
    });
    public AutomationSipReadiness GetSipReadiness()
    {
        var hostState = state.GetStatus().State;
        var registration = phone.Registration;
        var reason = hostState switch
        {
            "Stopping" => SipReadinessReason.Stopping,
            "Ready" => GetRegistrationReadiness(registration),
            _ => SipReadinessReason.HostNotReady
        };
        return new(registration.State, reason);
    }

    private SipReadinessReason GetRegistrationReadiness(RegistrationSnapshot registration) => registration.State switch
    {
        RegistrationState.Registered when connection.LastFailureCode == "CallStorageUnavailable" => SipReadinessReason.CallStorageUnavailable,
        RegistrationState.Registered => SipReadinessReason.Ready,
        RegistrationState.Registering => SipReadinessReason.Registering,
        RegistrationState.Reconnecting when registration.ErrorCode == "TlsHandshakeFailed" => SipReadinessReason.TlsHandshakeFailed,
        RegistrationState.Reconnecting => SipReadinessReason.Reconnecting,
        _ when !state.HasSipAccount => SipReadinessReason.AccountMissing,
        RegistrationState.Failed => registration.ErrorCode switch
        {
            "DatabaseNotReady" or "DatabaseMigrationRequired" => SipReadinessReason.DatabaseNotReady,
            "AccountInUse" => SipReadinessReason.AccountInUse,
            "TlsHandshakeFailed" => SipReadinessReason.TlsHandshakeFailed,
            "RegistrationFailed" => SipReadinessReason.RegistrationFailed,
            "AccountMissing" => SipReadinessReason.NotRegistered,
            _ => SipReadinessReason.ConnectionFailed
        },
        _ => SipReadinessReason.NotRegistered
    };
    public async Task HangUpAsync(Guid callId, CancellationToken token)
    {
        await SafeAsync(async () =>
        {
            CheckCallControl();
            var call = RequireActiveCall(callId);
            if (call.Direction == CallDirection.Incoming && call.State is CallState.Created or CallState.Ringing)
                state.RequireAccess(AutomationAccess.IncomingCallControl);
            await phone.HangUpAsync(callId, token).ConfigureAwait(false); return true;
        }).ConfigureAwait(false);
    }
    public AutomationCall GetCall(Guid callId)
    {
        CheckCallControl();
        var call = phone.GetCalls().SingleOrDefault(call => call.Id == callId) ?? throw new AutomationFault(AutomationFailure.NotFound);
        return new(call.Id, call.State.ToString());
    }
    public ImmutableArray<AutomationCurrentCall> GetCurrentCalls()
    {
        CheckCallControl();
        return phone.GetCalls().Where(AppTelephonyService.IsActive)
            .Select(call => new AutomationCurrentCall(call.Id, call.Direction, call.State)).ToImmutableArray();
    }
    public Task AnswerAsync(Guid callId, CancellationToken token) => ControlIncomingAsync(callId, phone.AnswerAsync, token);
    public Task RejectAsync(Guid callId, CancellationToken token) => ControlIncomingAsync(callId, phone.RejectAsync, token);
    public Task HoldAsync(Guid callId, CancellationToken token) =>
        ChangeHoldAsync(callId, CallState.Connected, CallState.Held, phone.HoldAsync, token);
    public Task ResumeAsync(Guid callId, CancellationToken token) =>
        ChangeHoldAsync(callId, CallState.Held, CallState.Connected, phone.ResumeAsync, token);
    public Task TransferAsync(Guid callId, string destination, CancellationToken token) =>
        ControlMediaAsync(callId, () =>
        {
            state.RequireAccess(AutomationAccess.TelephonyInitiation);
            return phone.TransferAsync(callId, ValidateTransferDestination(destination), token);
        });

    private static string ValidateTransferDestination(string destination)
    {
        if (string.IsNullOrWhiteSpace(destination) || destination.Length > 256
            || destination.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
            throw new AutomationFault(AutomationFailure.InvalidArgument);
        if (destination.StartsWith("sip:", StringComparison.OrdinalIgnoreCase) || destination.StartsWith("sips:", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var target = SIPURI.ParseSIPURI(destination);
                if (Uri.CheckHostName(target.HostAddress) == UriHostNameType.Unknown)
                    throw new AutomationFault(AutomationFailure.InvalidArgument);
                return target.ToString();
            }
            catch (SIPValidationException) { throw new AutomationFault(AutomationFailure.InvalidArgument); }
        }
        if (destination.Any(character => !char.IsAsciiDigit(character) && character is not ('+' or '*' or '#')))
            throw new AutomationFault(AutomationFailure.InvalidArgument);
        return destination;
    }

    private Task ChangeHoldAsync(Guid callId, CallState expected, CallState requested,
        Func<Guid, CancellationToken, Task> action, CancellationToken token) => ControlMediaAsync(callId, async () =>
    {
        if (RequireActiveCall(callId).State != expected)
            throw new AutomationFault(AutomationFailure.CallStateConflict);
        try { await action(callId, token).ConfigureAwait(false); }
        catch (TelephonyException error) when (error.Code is "InvalidState" or "NotConnected")
        {
            RequireActiveCall(callId);
            throw new AutomationFault(AutomationFailure.CallStateConflict);
        }
        if (RequireActiveCall(callId).State != requested)
            throw new AutomationFault(AutomationFailure.CallStateConflict);
    });
    public Task SendDtmfAsync(Guid callId, char digit, CancellationToken token) =>
        ControlMediaAsync(callId, () => phone.SendDtmfAsync(callId, digit, token));
    public Task SetMicrophoneMutedAsync(Guid callId, bool muted, CancellationToken token) =>
        ControlMediaAsync(callId, () => phone is IConversationAudioService audio
            ? audio.SetMicrophoneMutedAsync(callId, muted, token)
            : throw new AutomationFault(AutomationFailure.NotSupported));

    private Task ControlMediaAsync(Guid callId, Func<Task> action) => SafeAsync(async () =>
    {
        CheckCallControl();
        if (state.GetStatus().State != "Ready") throw new AutomationFault(AutomationFailure.NotReady);
        RequireConnectedOrHeld(callId);
        try { await action().ConfigureAwait(false); }
        catch (TelephonyException error) when (error.Code is "NotConnected" or "InvalidState" or "AudioUnavailable")
        {
            RequireConnectedOrHeld(callId);
            throw;
        }
        return true;
    });

    private void RequireConnectedOrHeld(Guid callId)
    {
        if (RequireActiveCall(callId).State is not (CallState.Connected or CallState.Held))
            throw new AutomationFault(AutomationFailure.CallStateConflict);
    }

    private Task ControlIncomingAsync(Guid callId, Func<Guid, CancellationToken, Task> action, CancellationToken token) => SafeAsync(async () =>
    {
        CheckCallControl();
        state.RequireAccess(AutomationAccess.IncomingCallControl);
        if (state.GetStatus().State != "Ready") throw new AutomationFault(AutomationFailure.NotReady);
        RequireRingingIncoming(callId);
        try { await action(callId, token).ConfigureAwait(false); }
        catch (TelephonyException error) when (error.Code is "CallNotActive" or "InvalidState" or "NotIncoming")
        {
            // The SIP runtime serializes commands, including actions from the UI.
            RequireRingingIncoming(callId);
            throw;
        }
        return true;
    });

    private CallSnapshot RequireActiveCall(Guid callId) =>
        phone.GetCalls().SingleOrDefault(call => call.Id == callId && AppTelephonyService.IsActive(call))
        ?? throw new AutomationFault(AutomationFailure.NotFound);

    private void RequireRingingIncoming(Guid callId)
    {
        var call = RequireActiveCall(callId);
        if (call.Direction != CallDirection.Incoming || call.State != CallState.Ringing)
            throw new AutomationFault(AutomationFailure.CallStateConflict);
    }
    private void Check()
    {
        if (state.GetStatus().State != "Ready") throw new AutomationFault(AutomationFailure.NotReady);
        if (_stopping) throw new AutomationFault(AutomationFailure.Stopping);
        state.RequireAccess(AutomationAccess.TelephonyInitiation);
    }
    private void CheckCallControl()
    {
        if (_stopping) throw new AutomationFault(AutomationFailure.Stopping);
        state.RequireAccess(AutomationAccess.Telephony);
    }
    private static async Task<T> SafeAsync<T>(Func<Task<T>> command)
    {
        try { return await command().ConfigureAwait(false); }
        catch (AutomationFault) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            throw new AutomationFault(error switch
            {
                LicenseAccessException or LexwareUnavailableException or UnauthorizedAccessException => AutomationFailure.AccessDenied,
                TelephonyException { Code: "Busy" or "AccountInUse" } => AutomationFailure.Busy,
                TelephonyException { Code: "NotRegistered" or "AccountMissing" or "DatabaseNotReady" or "DatabaseMigrationRequired" } => AutomationFailure.NotReady,
                TelephonyException { Code: "CallNotActive" } => AutomationFailure.NotFound,
                TelephonyException { Code: "NotSupported" } => AutomationFailure.NotSupported,
                TelephonyException { Code: "HoldRejected" or "TransferRejected" } => AutomationFailure.PeerRejected,
                TelephonyException { Code: "HoldTimedOut" } => AutomationFailure.Timeout,
                TelephonyException { Code: "InvalidDestination" } or ArgumentException => AutomationFailure.InvalidArgument,
                _ => AutomationFailure.ProviderUnavailable
            });
        }
    }
}
