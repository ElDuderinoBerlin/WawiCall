using DevExpress.XtraEditors;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Hosting;

public interface IClientKeyExitPrompt
{
    bool Confirm(IWin32Window owner);
    void ReportFailure(IWin32Window owner);
}

internal sealed class ClientKeyExitPrompt : IClientKeyExitPrompt
{
    public bool Confirm(IWin32Window owner) => XtraMessageBox.Show(owner,
        "Der Client-Key steht im Klartext in der lokalen appsettings.json. Soll er vor dem Beenden verschleiert werden? Das Format bietet keinen Schutz vor Auslesen oder Manipulation.",
        "Client-Key verschleiern", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    public void ReportFailure(IWin32Window owner) => XtraMessageBox.Show(owner,
        "Der verschleierte Client-Key konnte nicht in die lokale appsettings.json geschrieben werden. Zugriffsrechte prüfen. Die Anwendung bleibt geöffnet.",
        "Client-Key verschleiern", MessageBoxButtons.OK, MessageBoxIcon.Warning);
}

internal sealed class ClientKeyExitProtection(ProductAppSettings settings, IClientKeyExitPrompt prompt)
{
    internal bool TryComplete(IWin32Window owner)
    {
        using var waiting = owner is Control control ? new UiWaitCursor(control) : null;
        try
        {
            if (settings.HasPlaintextClientKey() && prompt.Confirm(owner)) settings.EncryptClientKey();
            return true;
        }
        catch (Exception) { prompt.ReportFailure(owner); return false; }
    }
}
