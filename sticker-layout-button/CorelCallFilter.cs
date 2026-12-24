using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StickerLayout;

[ComImport, Guid("00000016-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOleMessageFilter
{
    [PreserveSig] int HandleInComingCall(int type, nint caller, uint elapsed, nint info);
    [PreserveSig] int RetryRejectedCall(nint callee, uint elapsed, int rejection);
    [PreserveSig] int MessagePending(nint callee, uint elapsed, int pendingType);
}

// COM invokes this only when the server refused the individual call before dispatch.
// Never replay a page, a block, or the whole job on a COM exception.
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
internal sealed class CorelCallFilter : IOleMessageFilter, IDisposable
{
    [DllImport("ole32.dll")]
    internal static extern int CoRegisterMessageFilter(
        [MarshalAs(UnmanagedType.Interface)] IOleMessageFilter? current,
        [MarshalAs(UnmanagedType.Interface)] out IOleMessageFilter? previous);

    private readonly IOleMessageFilter? previous;
    private bool installed;
    internal const uint LimitMs = 15000;
    internal int Retries { get; private set; }

    public CorelCallFilter()
    {
        if (Application.OleRequired() != ApartmentState.STA)
            throw new InvalidOperationException("Не удалось подготовить обмен с CorelDRAW.");
        Marshal.ThrowExceptionForHR(CoRegisterMessageFilter(this, out previous));
        installed = true;
    }

    public int HandleInComingCall(int type, nint caller, uint elapsed, nint info) =>
        previous?.HandleInComingCall(type, caller, elapsed, info) ?? 0;

    public int RetryRejectedCall(nint callee, uint elapsed, int rejection)
    {
        if (rejection is not (1 or 2) || elapsed >= LimitMs) return -1;
        Retries++;
        return elapsed < 1000 ? 120 : 350;
    }

    public int MessagePending(nint callee, uint elapsed, int pendingType) =>
        previous?.MessagePending(callee, elapsed, pendingType) ?? 2;

    public void Dispose()
    {
        if (!installed) return;
        CoRegisterMessageFilter(previous, out _);
        installed = false;
        GC.KeepAlive(this);
    }
}
