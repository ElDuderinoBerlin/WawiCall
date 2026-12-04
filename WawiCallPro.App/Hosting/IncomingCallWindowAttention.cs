using System.Runtime.InteropServices;
using Quantarix.Windows.Win32;

namespace WawiCallPro.App.Hosting;

// Keep native attention scoped to the ringing call.
internal sealed class IncomingCallWindowAttention
{
    private const uint FlashTaskbar = 2;
    private const uint FlashCount = 5;
    private Form? _target;

    internal static void MinimizeWithoutActivation(Form window) =>
        User32.ShowWindow(window.Handle, ShowWindowOptions.SW_SHOWMINNOACTIVE);

    internal void BringToFront(Form window)
    {
        Stop();
        if (!User32.SetForegroundWindow(window.Handle)) Flash(window);
    }

    internal void Flash(Form window)
    {
        if (!ReferenceEquals(_target, window)) Stop();
        FlashTaskbarButton(window.Handle, FlashTaskbar, FlashCount);
        _target = window;
    }

    internal void Stop()
    {
        if (_target is { IsDisposed: false, IsHandleCreated: true } target)
            FlashTaskbarButton(target.Handle, 0, 0);
        _target = null;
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
