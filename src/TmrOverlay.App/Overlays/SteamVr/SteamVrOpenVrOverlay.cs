using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TmrOverlay.App.Overlays.SteamVr;

/// <summary>Windows x64 bindings for the explicitly versioned Valve OpenVR C interfaces.</summary>
internal sealed class SteamVrOpenVrOverlay : IDisposable
{
    // Slot order and calling conventions from Valve's OpenVR SDK v2.15.6 openvr_capi.h.
    private const string OverlayInterface = "FnTable:IVROverlay_028";
    private const string ApplicationsInterface = "FnTable:IVRApplications_008";
    private const string SystemInterface = "FnTable:IVRSystem_026";
    private const int OverlayApplicationType = 2;
    private const int SeatedTrackingOrigin = 0;
    private const int NoOverlayInput = 0;
    private const int CreateOverlaySlot = 1;
    private const int DestroyOverlaySlot = 3;
    private const int SetOverlayWidthSlot = 22;
    private const int SetOverlayTransformAbsoluteSlot = 33;
    private const int ShowOverlaySlot = 43;
    private const int HideOverlaySlot = 44;
    private const int SetOverlayInputMethodSlot = 50;
    private const int SetOverlayRawSlot = 62;
    private const int IsDashboardVisibleSlot = 68;
    private const int GetCurrentSceneProcessIdSlot = 30;
    private const int IsTrackedDeviceConnectedSlot = 21;
    private const uint HeadsetDeviceIndex = 0;

    private readonly nint _library;
    private readonly Shutdown _shutdown;
    private readonly OverlayHandleCall _destroy;
    private readonly OverlayHandleCall _show;
    private readonly OverlayHandleCall _hide;
    private readonly SetOverlayRaw _upload;
    private readonly IsDashboardVisible _isDashboardVisible;
    private readonly GetSceneProcessId _sceneProcessId;
    private readonly IsDeviceConnected _isDeviceConnected;
    private readonly ulong _overlayHandle;
    private Process? _iRacingProcess;

    private SteamVrOpenVrOverlay(nint library, Shutdown shutdown, nint overlay, nint applications, nint system)
    {
        _library = library;
        _shutdown = shutdown;
        _destroy = Method<OverlayHandleCall>(overlay, DestroyOverlaySlot);
        _show = Method<OverlayHandleCall>(overlay, ShowOverlaySlot);
        _hide = Method<OverlayHandleCall>(overlay, HideOverlaySlot);
        _upload = Method<SetOverlayRaw>(overlay, SetOverlayRawSlot);
        _isDashboardVisible = Method<IsDashboardVisible>(overlay, IsDashboardVisibleSlot);
        _sceneProcessId = Method<GetSceneProcessId>(applications, GetCurrentSceneProcessIdSlot);
        _isDeviceConnected = Method<IsDeviceConnected>(system, IsTrackedDeviceConnectedSlot);
        var setWidth = Method<SetOverlayWidth>(overlay, SetOverlayWidthSlot);
        var setTransform = Method<SetOverlayTransform>(overlay, SetOverlayTransformAbsoluteSlot);
        var setInput = Method<SetOverlayInputMethod>(overlay, SetOverlayInputMethodSlot);
        var create = Method<CreateOverlay>(overlay, CreateOverlaySlot);

        Check(create("com.tmr-overlay.steamvr.flags", "TmrOverlay Flags", out _overlayHandle));
        try
        {
            // OpenVR uses meters with +X to the right, +Y up, and -Z forward.
            var pose = new OverlayTransform
            {
                Elements = [1f, 0f, 0f, 0.42f, 0f, 1f, 0f, -0.27f, 0f, 0f, 1f, -1.25f],
            };
            Check(setWidth(_overlayHandle, 0.25f));
            Check(setTransform(_overlayHandle, SeatedTrackingOrigin, ref pose));
            Check(setInput(_overlayHandle, NoOverlayInput));
            Check(_hide(_overlayHandle));
        }
        catch
        {
            _destroy(_overlayHandle);
            throw;
        }
    }

    public static SteamVrOpenVrOverlay Open()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            throw new SteamVrWorkerException(SteamVrWorkerExit.ClientUnavailable);
        }

        if (!IsSteamVrRunning())
        {
            throw new SteamVrWorkerException(SteamVrWorkerExit.RuntimeNotRunning);
        }

        var library = LoadRegisteredClient();
        try
        {
            var isHmdPresent = Export<IsHmdPresent>(library, "VR_IsHmdPresent");
            if (!isHmdPresent())
            {
                throw new SteamVrWorkerException(SteamVrWorkerExit.HeadsetUnavailable);
            }

            var init = Export<Initialize>(library, "VR_InitInternal");
            var shutdown = Export<Shutdown>(library, "VR_ShutdownInternal");
            var getInterface = Export<GetGenericInterface>(library, "VR_GetGenericInterface");
            init(out var error, OverlayApplicationType);
            if (error != 0)
            {
                throw new SteamVrWorkerException(SteamVrWorkerExit.IncompatibleRuntime);
            }

            try
            {
                return new SteamVrOpenVrOverlay(
                    library,
                    shutdown,
                    Interface(getInterface, OverlayInterface),
                    Interface(getInterface, ApplicationsInterface),
                    Interface(getInterface, SystemInterface));
            }
            catch
            {
                shutdown();
                throw;
            }
        }
        catch
        {
            NativeLibrary.Free(library);
            throw;
        }
    }

    public bool IsIRacingInHeadset()
    {
        var scenePid = _sceneProcessId();
        if (scenePid == 0 || scenePid > int.MaxValue || !_isDeviceConnected(HeadsetDeviceIndex) || _isDashboardVisible())
        {
            return false;
        }

        if (_iRacingProcess?.Id == (int)scenePid && !_iRacingProcess.HasExited)
        {
            return true;
        }

        _iRacingProcess?.Dispose();
        _iRacingProcess = null;
        Process? scene = null;
        try
        {
            scene = Process.GetProcessById((int)scenePid);
            if (!scene.HasExited && string.Equals(scene.ProcessName, "iRacingSim64DX11", StringComparison.OrdinalIgnoreCase))
            {
                _iRacingProcess = scene;
                scene = null;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // The scene may disappear between the OpenVR query and opening the process.
        }
        finally
        {
            scene?.Dispose();
        }

        return _iRacingProcess is not null;
    }

    public void Show(byte[] pixels)
    {
        Check(_upload(_overlayHandle, pixels, SteamVrFlagImage.Width, SteamVrFlagImage.Height, 4));
        Check(_show(_overlayHandle));
    }

    public void Hide() => Check(_hide(_overlayHandle));

    public void Dispose()
    {
        _iRacingProcess?.Dispose();
        _hide(_overlayHandle);
        _destroy(_overlayHandle);
        _shutdown();
        NativeLibrary.Free(_library);
    }

    private static bool IsSteamVrRunning()
    {
        var servers = Process.GetProcessesByName("vrserver");
        foreach (var server in servers)
        {
            server.Dispose();
        }

        return servers.Length > 0;
    }

    private static nint LoadRegisteredClient()
    {
        try
        {
            var registryPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "openvr", "openvrpaths.vrpath");
            using var stream = File.OpenRead(registryPath);
            using var paths = JsonDocument.Parse(stream);
            if (paths.RootElement.ValueKind == JsonValueKind.Object
                && paths.RootElement.TryGetProperty("runtime", out var runtimes)
                && runtimes.ValueKind == JsonValueKind.Array && runtimes.GetArrayLength() > 0
                && runtimes[0].ValueKind == JsonValueKind.String && runtimes[0].GetString() is { } runtimePath
                && Path.IsPathFullyQualified(runtimePath)
                && NativeLibrary.TryLoad(Path.Combine(runtimePath, "bin", "win64", "openvr_api.dll"), out var library))
            {
                return library;
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException or BadImageFormatException)
        {
            // The SteamVR installation or registry is missing or unreadable.
        }

        throw new SteamVrWorkerException(SteamVrWorkerExit.ClientUnavailable);
    }

    private static T Export<T>(nint library, string symbol) where T : Delegate =>
        NativeLibrary.TryGetExport(library, symbol, out var pointer)
            ? Marshal.GetDelegateForFunctionPointer<T>(pointer)
            : throw new SteamVrWorkerException(SteamVrWorkerExit.IncompatibleRuntime);

    private static nint Interface(GetGenericInterface getInterface, string version)
    {
        var pointer = getInterface(version, out var error);
        return pointer != 0 && error == 0
            ? pointer
            : throw new SteamVrWorkerException(SteamVrWorkerExit.IncompatibleRuntime);
    }

    private static T Method<T>(nint table, int slot) where T : Delegate
    {
        var pointer = Marshal.ReadIntPtr(table, slot * IntPtr.Size);
        return pointer != 0
            ? Marshal.GetDelegateForFunctionPointer<T>(pointer)
            : throw new SteamVrWorkerException(SteamVrWorkerExit.IncompatibleRuntime);
    }

    private static void Check(int error)
    {
        if (error != 0)
        {
            throw new SteamVrWorkerException(SteamVrWorkerExit.OverlayFailure);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OverlayTransform
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 12)]
        public float[] Elements;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint Initialize(out int error, int applicationType);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Shutdown();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool IsHmdPresent();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint GetGenericInterface([MarshalAs(UnmanagedType.LPUTF8Str)] string version, out int error);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateOverlay(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string key,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        out ulong handle);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int OverlayHandleCall(ulong handle);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetOverlayWidth(ulong handle, float meters);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetOverlayTransform(ulong handle, int origin, ref OverlayTransform transform);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetOverlayInputMethod(ulong handle, int inputMethod);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetOverlayRaw(ulong handle, [In] byte[] pixels, uint width, uint height, uint bytesPerPixel);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool IsDashboardVisible();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint GetSceneProcessId();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool IsDeviceConnected(uint index);
}
