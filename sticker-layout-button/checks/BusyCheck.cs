using System.Runtime.InteropServices;
using System.Windows.Forms;
using StickerLayout;

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
internal sealed class BusyCheck : IOleMessageFilter
{
    private volatile int remaining;
    public int HandleInComingCall(int type, nint caller, uint elapsed, nint info)
    {
        if (remaining == 0) return 0;
        return remaining--;
    }

    public int RetryRejectedCall(nint callee, uint elapsed, int rejection) => -1;
    public int MessagePending(nint callee, uint elapsed, int pendingType) => 2;

    [STAThread]
    static int Main()
    {
        var server = new BusyCheck();
        using var ready = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        object? dictionary = null;
        var thread = new Thread(() =>
        {
            Application.OleRequired();
            dictionary = Activator.CreateInstance(Type.GetTypeFromProgID("Scripting.Dictionary", true)!);
            Marshal.ThrowExceptionForHR(CorelCallFilter.CoRegisterMessageFilter(server, out var old));
            ready.Set();
            while (!done.Wait(2)) Application.DoEvents();
            CorelCallFilter.CoRegisterMessageFilter(old, out _);
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            if (!ready.Wait(5000)) throw new TimeoutException();
            using var filter = new CorelCallFilter();
            dynamic data = dictionary!;
            if (data.Count != 0) throw new InvalidOperationException();
            server.remaining = 2;
            data.Add("тест", 1);
            if (filter.Retries != 2 || data.Count != 1 || server.remaining != 0)
                throw new Exception($"Повторов {filter.Retries}, записей {data.Count}, осталось {server.remaining}.");
            if (filter.RetryRejectedCall(0, CorelCallFilter.LimitMs, 1) != -1 ||
                filter.RetryRejectedCall(0, 0, 3) != -1)
                throw new Exception("Ошибка ограничения повторов.");
            Console.WriteLine("Два отказа COM, одна запись. Проверены ограничение времени и отказ от повтора неизвестной ошибки.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { done.Set(); thread.Join(3000); }
    }
}
