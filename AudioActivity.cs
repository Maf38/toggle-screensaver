using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace ToggleScreensaver;

/// <summary>
/// Flux audio actifs (lecture ou capture, même silencieux) : Windows les compte comme des demandes de non-veille,
/// donc l'application les respecte aussi. Aucun droit d'administrateur nécessaire.
/// </summary>
public static class AudioActivity
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorClass { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator { int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection { int GetCount(out uint count); int Item(uint index, out IMMDevice device); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        int OpenPropertyStore(int access, out IPropertyStore store);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore { int GetCount(out uint count); int GetAt(uint index, out PropertyKey key); int GetValue(ref PropertyKey key, out PropVariant value); }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid FormatId; public uint PropertyId; }

    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Pointer; }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2 { int M1(); int M2(); int GetSessionEnumerator(out IAudioSessionEnumerator sessions); }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator { int GetCount(out int count); int GetSession(int index, out IAudioSessionControl session); }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl { int GetState(out int state); }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        int GetState(out int state); int M1(); int M2(); int M3(); int M4(); int M5(); int M6(); int M7(); int M8();
        int GetSessionIdentifier(out IntPtr id); int GetSessionInstanceIdentifier(out IntPtr id); int GetProcessId(out uint pid);
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    private const int DataFlowAll = 2, DeviceStateActive = 1, SessionStateActive = 1;
    private static readonly Guid SessionManagerIid = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

    /// <summary>Un libellé par flux actif (« processus(pid)@périphérique ») ; vide si aucun. Ne lève jamais d'exception.</summary>
    public static List<string> ActiveStreams()
    {
        var result = new List<string>();
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorClass();
            enumerator.EnumAudioEndpoints(DataFlowAll, DeviceStateActive, out var devices);
            devices.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                devices.Item(i, out var device);
                var name = DeviceName(device);
                var iid = SessionManagerIid;
                device.Activate(ref iid, 23, IntPtr.Zero, out var manager);
                ((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions);
                sessions.GetCount(out var n);
                for (var j = 0; j < n; j++)
                {
                    sessions.GetSession(j, out var session);
                    session.GetState(out var state);
                    if (state != SessionStateActive) continue;

                    uint pid = 0;
                    try { ((IAudioSessionControl2)session).GetProcessId(out pid); } catch (Exception) { /* processus inconnu */ }
                    var process = "?";
                    try { process = pid == 0 ? "SystemSounds" : Process.GetProcessById((int)pid).ProcessName; } catch (Exception) { /* terminé entre-temps */ }
                    result.Add(string.Create(CultureInfo.InvariantCulture, $"{process}({pid})@{name}"));
                }
            }
        }
        catch (Exception ex)
        {
            // Impossible de lire l'audio : on ne bloque pas la veille pour autant, mais on le dit dans le journal.
            Debug.WriteLine($"AudioActivity : {ex.Message}");
        }
        return result;
    }

    private static string DeviceName(IMMDevice device)
    {
        try
        {
            device.OpenPropertyStore(0, out var store);
            var key = new PropertyKey { FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), PropertyId = 14 }; // PKEY_Device_FriendlyName
            store.GetValue(ref key, out var value);
            var name = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null; // VT_LPWSTR
            PropVariantClear(ref value);
            return name ?? "?";
        }
        catch (Exception)
        {
            return "?";
        }
    }
}
