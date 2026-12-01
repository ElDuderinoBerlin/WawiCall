using System.Runtime.InteropServices;
using Quantarix.Windows.Win32;

namespace WawiCallPro.App.Hosting;

// Keep native attention scoped to the ringing call. The topmost fallback does not take keyboard focus.
internal sealed class IncomingCallWindowAttention
{
    private const uint FlashTaskbar = 2;
    private const uint FlashCount = 5;
    private Form? _target;
    private bool _madeTopmost;
    private bool _flashing;

    internal static void MinimizeWithoutActivation(Form window) =>
        User32.ShowWindow(window.Handle, ShowWindowOptions.SW_SHOWMINNOACTIVE);

    internal void BringToFront(Form window)
    {
        if (_flashing) Stop();
        SetTarget(window);
        if (User32.SetForegroundWindow(window.Handle) || window.TopMost) return;
        window.TopMost = true;
        _madeTopmost = true;
    }

    internal void Flash(Form window)
    {
        if (_madeTopmost) Stop();
        SetTarget(window);
        FlashTaskbarButton(window.Handle, FlashTaskbar, FlashCount);
        _flashing = true;
    }

    internal void Stop()
    {
        if (_target is { IsDisposed: false, IsHandleCreated: true } target)
        {
            if (_flashing) FlashTaskbarButton(target.Handle, 0, 0);
            if (_madeTopmost) target.TopMost = false;
        }
        _target = null;
        _madeTopmost = _flashing = false;
    }

    private void SetTarget(Form window)
    {
        if (!ReferenceEquals(_target, window)) Stop();
        _target = window;
    }

    private static void FlashTaskbarButton(IntPtr handle, uint flags, uint count)
    {
        var info = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = handle, Flags = flags, Count = count };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashInfo info);
}
