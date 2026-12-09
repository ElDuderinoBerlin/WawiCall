using WawiCallPro.Interfaces.Telephony;
using DevExpress.XtraEditors.Controls;
using DevExpress.Utils.Svg;
using WawiCallPro.App.Hosting;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.App.Views;

public partial class SettingsPage
{
    private readonly CancellationTokenSource _sipUiLifetime = new();
    private static readonly Lazy<SvgImage> PasswordShowIcon = new(() => RibbonIconHelper.Load("PasswordShow"));
    private static readonly Lazy<SvgImage> PasswordHideIcon = new(() => RibbonIconHelper.Load("PasswordHide"));

    private void SetSipPasswordVisibility(bool visible)
    {
        var start = passwordEdit.SelectionStart;
        var length = passwordEdit.SelectionLength;
        passwordEdit.Properties.UseSystemPasswordChar = !visible;
        passwordVisibilityButton.ImageOptions.SvgImage = visible ? PasswordHideIcon.Value : PasswordShowIcon.Value;
        passwordVisibilityButton.ToolTip = visible ? "Kennwort ausblenden" : "Kennwort anzeigen";
        passwordVisibilityButton.Caption = passwordVisibilityButton.ToolTip;
        passwordEdit.SelectionStart = start;
        passwordEdit.SelectionLength = length;
    }

    private void PasswordVisibility_Click(object? sender, ButtonPressedEventArgs e)
    {
        if (!ReferenceEquals(e.Button, passwordVisibilityButton)) return;
        if (passwordEdit.Properties.UseSystemPasswordChar && passwordEdit.Text.Length == 0
            && CurrentSipProfile?.Account?.Password is { } stored && _workspace is not null)
        {
            try
            {
                using var secret = _workspace.Secrets.Unprotect(stored, WawiCallPro.Utilities.Configuration.SipAccountOptions.PasswordPurpose);
                passwordEdit.Text = secret.Reveal();
            }
            catch (WawiCallPro.Utilities.Security.SecretProtectionException)
            {
                ReportSettingsNotice(WawiCallPro.Utilities.Operations.OperationEvent.SettingsValidationFailed);
                return;
            }
        }
        SetSipPasswordVisibility(passwordEdit.Properties.UseSystemPasswordChar);
    }

    private async void SipConnect_Click(object? sender, EventArgs e)
    {
        if (_operation is null || _workspace?.TelephonyConnection is null) return;
        await _operation.RunAsync(async token =>
        {
            // Saving reloads the form. Keep the draft available for correction and retry,
            // including failures reported asynchronously after ConnectAsync returns.
            var passwordDraft = passwordEdit.Text;
            try { await SaveAsync(token); }
            finally
            {
                if (!IsDisposed && !token.IsCancellationRequested)
                {
                    passwordEdit.Text = passwordDraft;
                    SetSipPasswordVisibility(false);
                }
            }
            try { await _workspace.TelephonyConnection.ConnectAsync(token); }
            catch (TelephonyException error)
            {
                // The backend already logged the registration failure. Keep the reason beside the SIP controls.
                UpdateSipStatus();
                sipStatus.Text = SipRegistrationMessages.Get(SipRegistrationMessages.ForCode(error.Code));
                return;
            }
            UpdateSipStatus();
        });
    }

    private async void SipDisconnect_Click(object? sender, EventArgs e)
    {
        if (_operation is null || _workspace?.TelephonyConnection is null ||
            _workspace.Telephony?.Registration is not { State: RegistrationState.Registered, CanDisconnect: true }) return;
        await _operation.RunAsync(async token =>
        {
            await _workspace.TelephonyConnection.DisconnectAsync(token);
            UpdateSipStatus();
        });
    }

    private async void SipRegistration_Changed(object? sender, RegistrationChangedEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { await InvokeAsync(UpdateSipStatus, _sipUiLifetime.Token); }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    private void UpdateSipStatus()
    {
        var registration = _workspace?.Telephony?.Registration;
        var state = registration?.State ?? RegistrationState.Stopped;
        sipStatus.Text = state switch
        {
            RegistrationState.Registering => "Anmeldung läuft …",
            RegistrationState.Registered => "Angemeldet",
            RegistrationState.Reconnecting => SipRegistrationMessages.Get(SipRegistrationMessages.ForCode(registration?.ErrorCode ?? "RegistrationRetry")),
            RegistrationState.Failed => SipRegistrationMessages.Get(SipRegistrationMessages.ForCode(registration?.ErrorCode ?? "RegistrationFailed")),
            _ => "Nicht angemeldet"
        };
        if (state is RegistrationState.Registered or RegistrationState.Registering or RegistrationState.Reconnecting)
        {
            var profileId = registration?.SipProfileId;
            var connectedName = _sipProfiles.FirstOrDefault(profile => profile.Id == profileId)?.Name ?? "bestehendes Konto";
            sipStatus.Text += " · " + connectedName;
            if (profileId != _editingSipProfileId) sipStatus.Text += " (anderes Profil für nächste Anmeldung ausgewählt)";
        }
        sipConnectButton.Enabled = _workspace?.TelephonyConnection is not null &&
            state is RegistrationState.Stopped or RegistrationState.Reconnecting or RegistrationState.Failed;
        sipDisconnectButton.Enabled = _workspace?.TelephonyConnection is not null &&
            registration is { State: RegistrationState.Registered, CanDisconnect: true };
    }
}
