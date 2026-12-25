using System;
using System.Runtime.InteropServices;

namespace EdgeNotch.Interop
{
    /// <summary>
    /// Minimal COM interop for the default audio render endpoint volume
    /// (MMDevice API + IAudioEndpointVolume). Enough to read and set the
    /// master volume scalar and mute state.
    /// </summary>
    internal static class CoreAudio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        private enum EDataFlow { eRender, eCapture, eAll }
        private enum ERole { eConsole, eMultimedia, eCommunications }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int NotImpl1();
            int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppDevice);
            // remaining methods unused
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out int pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, ref Guid eventContext);
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid eventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid eventContext);
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid eventContext);
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid eventContext);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
            // remaining methods unused
        }

        private static IAudioEndpointVolume? GetEndpointVolume()
        {
            var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device) != 0 || device == null)
                return null;

            var iid = typeof(IAudioEndpointVolume).GUID;
            const int CLSCTX_ALL = 23;
            if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var o) != 0 || o == null)
                return null;

            return (IAudioEndpointVolume)o;
        }

        /// <summary>0.0 - 1.0, or -1 if unavailable.</summary>
        public static float GetVolume()
        {
            try
            {
                var ep = GetEndpointVolume();
                if (ep == null) return -1f;
                return ep.GetMasterVolumeLevelScalar(out var v) == 0 ? v : -1f;
            }
            catch { return -1f; }
        }

        public static void SetVolume(float scalar)
        {
            try
            {
                var ep = GetEndpointVolume();
                if (ep == null) return;
                var ctx = Guid.Empty;
                scalar = Math.Clamp(scalar, 0f, 1f);
                ep.SetMasterVolumeLevelScalar(scalar, ref ctx);
            }
            catch { /* best effort */ }
        }

        public static bool GetMute()
        {
            try
            {
                var ep = GetEndpointVolume();
                if (ep == null) return false;
                return ep.GetMute(out var m) == 0 && m;
            }
            catch { return false; }
        }

        public static void SetMute(bool mute)
        {
            try
            {
                var ep = GetEndpointVolume();
                if (ep == null) return;
                var ctx = Guid.Empty;
                ep.SetMute(mute, ref ctx);
            }
            catch { /* best effort */ }
        }
    }
}
