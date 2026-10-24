using System.Runtime.InteropServices;

namespace RconixAgent.Services;

internal sealed class NativeConsoleLogListener : IDisposable
{
    private const int MethodCount = 5;
    private const int DoNotEcho = 2;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Registration(nint listener);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void LogCallback(nint self, nint context, nint message);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void FlushCallback(nint self);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void ChannelCallback(nint self, int channel);

    private static readonly FlushCallback Flush = static _ => { /* No local buffer to flush. */ };
    private static readonly ChannelCallback ChannelChanged = static (_, _) => { /* Channel settings stay engine-owned. */ };
    private readonly Registration _unregister;
    private readonly LogCallback _log;
    private readonly nint _vtable;
    private readonly nint _listener;
    private nint _library;
    private int _disposed;

    public static NativeConsoleLogListener Attach(string libraryPath, Action<string> onLog, Func<bool> isStreaming)
    {
        nint library = NativeLibrary.Load(libraryPath);
        try
        {
            Registration register = Marshal.GetDelegateForFunctionPointer<Registration>(
                NativeLibrary.GetExport(library, "LoggingSystem_RegisterLoggingListener"));
            Registration unregister = Marshal.GetDelegateForFunctionPointer<Registration>(
                NativeLibrary.GetExport(library, "LoggingSystem_UnregisterLoggingListener"));
            return new NativeConsoleLogListener(register, unregister, onLog, isStreaming) { _library = library };
        }
        catch
        {
            NativeLibrary.Free(library);
            throw;
        }
    }

    internal NativeConsoleLogListener(Registration register, Registration unregister, Action<string> onLog,
        Func<bool> isStreaming)
    {
        _unregister = unregister;
        _log = (_, context, message) =>
        {
            try
            {
                if (Volatile.Read(ref _disposed) != 0 || !isStreaming() || message == 0 ||
                    (context != 0 && (Marshal.ReadInt32(context, sizeof(int)) & DoNotEcho) != 0))
                {
                    return;
                }
                string? text = Marshal.PtrToStringUTF8(message);
                if (!string.IsNullOrEmpty(text))
                {
                    onLog(text);
                }
            }
            catch (Exception)
            {
                // Managed exceptions must never unwind through the engine's native logging callback.
            }
        };
        _vtable = Marshal.AllocHGlobal(MethodCount * nint.Size);
        try
        {
            _listener = Marshal.AllocHGlobal(nint.Size);
            Marshal.WriteIntPtr(_listener, _vtable);
            Marshal.WriteIntPtr(_vtable, 0, Marshal.GetFunctionPointerForDelegate(_log));
            Marshal.WriteIntPtr(_vtable, nint.Size, Marshal.GetFunctionPointerForDelegate(Flush));
            for (int i = 2; i < MethodCount; i++)
            {
                Marshal.WriteIntPtr(_vtable, i * nint.Size, Marshal.GetFunctionPointerForDelegate(ChannelChanged));
            }
            register(_listener);
        }
        catch
        {
            Marshal.FreeHGlobal(_listener);
            Marshal.FreeHGlobal(_vtable);
            throw;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        _unregister(_listener);
        Marshal.FreeHGlobal(_listener);
        Marshal.FreeHGlobal(_vtable);
        if (_library != 0)
        {
            NativeLibrary.Free(_library);
        }
        GC.KeepAlive(_log);
    }
}
