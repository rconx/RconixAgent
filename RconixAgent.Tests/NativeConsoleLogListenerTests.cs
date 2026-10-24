using System.Runtime.InteropServices;
using RconixAgent.Services;

namespace RconixAgent.Tests;

public sealed class NativeConsoleLogListenerTests
{
    [Fact]
    public void CapturesUtf8OnlyWhileStreamingAndRespectsDoNotEchoFlags()
    {
        nint registered = 0;
        bool streaming = false;
        List<string> messages = [];
        using NativeConsoleLogListener listener = new(pointer => registered = pointer, _ => { },
            messages.Add, () => streaming);
        nint table = Marshal.ReadIntPtr(registered);
        NativeConsoleLogListener.LogCallback log = Marshal.GetDelegateForFunctionPointer<NativeConsoleLogListener.LogCallback>(
            Marshal.ReadIntPtr(table));
        nint message = Marshal.StringToCoTaskMemUTF8("Native engine output é\n");
        nint context = Marshal.AllocHGlobal(8);
        try
        {
            Marshal.WriteInt32(context, 4, 0);
            log(registered, context, message);
            Assert.Empty(messages);
            streaming = true;
            log(registered, context, message);
            Marshal.WriteInt32(context, 4, 2);
            log(registered, context, message);
            Assert.Equal(["Native engine output é\n"], messages);
            Marshal.WriteInt32(context, 4, 1);
            log(registered, context, message);
            Assert.Equal(2, messages.Count);
            Marshal.GetDelegateForFunctionPointer<NativeConsoleLogListener.FlushCallback>(
                Marshal.ReadIntPtr(table, nint.Size))(registered);
            for (int i = 2; i < 5; i++)
            {
                Marshal.GetDelegateForFunctionPointer<NativeConsoleLogListener.ChannelCallback>(
                    Marshal.ReadIntPtr(table, i * nint.Size))(registered, 1);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(message);
            Marshal.FreeHGlobal(context);
        }
    }

    [Fact]
    public void UnregistersBeforeReleasingItsNativeObjectAndDisposesOnce()
    {
        nint registered = 0;
        int unregisters = 0;
        using NativeConsoleLogListener listener = new(pointer => registered = pointer, pointer =>
        {
            Assert.Equal(registered, pointer);
            Assert.NotEqual(0, Marshal.ReadIntPtr(pointer));
            unregisters++;
        }, _ => throw new InvalidOperationException("No logs expected"), () => true);
        listener.Dispose();
        listener.Dispose();
        Assert.Equal(1, unregisters);
    }

    [Fact]
    public void ManagedFailuresCannotEscapeTheNativeLoggingCallback()
    {
        nint registered = 0;
        using NativeConsoleLogListener listener = new(pointer => registered = pointer, _ => { },
            _ => throw new InvalidOperationException("Send failed"), () => true);
        NativeConsoleLogListener.LogCallback log = Marshal.GetDelegateForFunctionPointer<NativeConsoleLogListener.LogCallback>(
            Marshal.ReadIntPtr(Marshal.ReadIntPtr(registered)));
        nint message = Marshal.StringToCoTaskMemUTF8("native output");
        try
        {
            Exception? failure = Record.Exception(() => log(registered, 0, message));
            Assert.Null(failure);
        }
        finally
        {
            Marshal.FreeCoTaskMem(message);
        }
    }
}
