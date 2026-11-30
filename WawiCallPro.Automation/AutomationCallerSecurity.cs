using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WawiCallPro.Automation;

internal static unsafe class AutomationCallerSecurity
{
    internal const int AccessDenied = unchecked((int)0x80070005);
    private const int TokenIntegrityLevel = 25;
    private const int TokenLogonSid = 28;
    private const int MediumIntegrity = 0x2000;
    private const int LocalExecute = 0x3; // COM_RIGHTS_EXECUTE | COM_RIGHTS_EXECUTE_LOCAL
    private static volatile SecurityIdentifier? _allowedLogon;

    internal static void Configure()
    {
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        var user = identity.User ?? throw new InvalidOperationException("Windows user SID unavailable.");
        var group = identity.Owner ?? user;
        var logon = ReadTokenSid(identity.AccessToken, TokenLogonSid, IntPtr.Size);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var acl = new RawAcl(GenericAcl.AclRevision, 2);
        acl.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, LocalExecute, logon, false, null));
        acl.InsertAce(1, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, LocalExecute, system, false, null));

        var ownerBytes = new byte[user.BinaryLength];
        var groupBytes = new byte[group.BinaryLength];
        var aclBytes = new byte[acl.BinaryLength];
        user.GetBinaryForm(ownerBytes, 0);
        group.GetBinaryForm(groupBytes, 0);
        acl.GetBinaryForm(aclBytes, 0);
        fixed (byte* owner = ownerBytes, primaryGroup = groupBytes, dacl = aclBytes)
        {
            var descriptor = new SecurityDescriptor
            {
                Revision = 1, Control = 0x0004, Owner = owner, Group = primaryGroup, Dacl = dacl
            };
            // COM requires an absolute descriptor with no SACL. Call admission checks integrity separately.
            Marshal.ThrowExceptionForHR(CoInitializeSecurity(&descriptor, -1, 0, 0, 2, 2, 0, 0, 0));
        }
        _allowedLogon = logon;
    }

    internal static bool IsCallerAllowed()
    {
        // In-process contract tests exercise the facade directly, before a COM server is published.
        if (_allowedLogon is not { } logon) return true;
        if (CoImpersonateClient() < 0) return false;
        var allowed = false;
        try
        {
            using var caller = WindowsIdentity.GetCurrent(ifImpersonating: true);
            if (caller is not null)
            {
                var integrity = ReadTokenSid(caller.AccessToken, TokenIntegrityLevel, 0).Value;
                allowed = IsAllowedIntegrity(integrity) && (caller.User?.IsWellKnown(WellKnownSidType.LocalSystemSid) == true
                    || logon.Equals(ReadTokenSid(caller.AccessToken, TokenLogonSid, IntPtr.Size)));
            }
        }
        catch (Exception) { }
        finally
        {
            if (CoRevertToSelf() < 0) allowed = false;
        }
        return allowed;
    }

    internal static bool IsAllowedIntegrity(string integrity) =>
        integrity.StartsWith("S-1-16-", StringComparison.Ordinal) &&
        int.TryParse(integrity.AsSpan(7), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var level) && level >= MediumIntegrity;

    private static SecurityIdentifier ReadTokenSid(SafeAccessTokenHandle token, int informationClass, int sidOffset)
    {
        _ = GetTokenInformation(token, informationClass, null, 0, out var length);
        if (length < sidOffset + IntPtr.Size) throw new Win32Exception(Marshal.GetLastWin32Error());
        var buffer = new byte[length];
        fixed (byte* pointer = buffer)
        {
            if (!GetTokenInformation(token, informationClass, pointer, length, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (informationClass == TokenLogonSid && *(int*)pointer != 1)
                throw new InvalidOperationException("Windows logon SID unavailable.");
            return new SecurityIdentifier(*(nint*)(pointer + sidOffset));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityDescriptor
    {
        internal byte Revision;
        internal byte Reserved;
        internal ushort Control;
        internal byte* Owner;
        internal byte* Group;
        internal byte* Sacl;
        internal byte* Dacl;
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeSecurity(SecurityDescriptor* descriptor, int authServices, nint services, nint reserved1,
        uint authLevel, uint impersonationLevel, nint authList, uint capabilities, nint reserved3);
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoImpersonateClient();
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoRevertToSelf();
    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass, byte* buffer, int length, out int returned);
}
