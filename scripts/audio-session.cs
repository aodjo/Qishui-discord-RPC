using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

// Read-only Core Audio session inspection. No audio is recorded or controlled.
namespace QishuiPresence {
    public class AudioState {
        public bool available, active;
        public int matchedSessions, meteredSessions;
        public float peak;
        public long appStartedAt;
        public string error;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class DeviceEnumerator {}

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceEnumerator {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint state, out IDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr callback);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr callback);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceCollection {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice {
        [PreserveSig] int Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        [PreserveSig] int OpenPropertyStore(uint access, out IntPtr store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionManager {
        [PreserveSig] int GetAudioSessionControl(IntPtr guid, uint flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr guid, uint flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out ISessionEnumerator enumerator);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionEnumerator {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionControl2 {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr context);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid grouping);
        [PreserveSig] int SetGroupingParam(ref Guid grouping, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr callback);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr callback);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeter {
        [PreserveSig] int GetPeakValue(out float peak);
        [PreserveSig] int GetMeteringChannelCount(out uint channels);
        [PreserveSig] int GetChannelsPeakValues(uint channels, IntPtr values);
        [PreserveSig] int QueryHardwareSupport(out uint mask);
    }

    public static class AudioSessions {
        static void Release(object value) {
            if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
        }

        public static AudioState Read() {
            var result = new AudioState();
            var ids = new HashSet<uint>();
            foreach (var process in Process.GetProcessesByName("SodaMusic")) {
                using (process) {
                    ids.Add((uint)process.Id);
                    try {
                        long started = new DateTimeOffset(process.StartTime).ToUnixTimeMilliseconds();
                        if (result.appStartedAt == 0 || started < result.appStartedAt) result.appStartedAt = started;
                    } catch (System.ComponentModel.Win32Exception) { }
                }
            }
            IDeviceEnumerator devices = null;
            IDeviceCollection endpoints = null;
            try {
                devices = (IDeviceEnumerator)new DeviceEnumerator();
                Marshal.ThrowExceptionForHR(devices.EnumAudioEndpoints(0, 1, out endpoints));
                uint count;
                Marshal.ThrowExceptionForHR(endpoints.GetCount(out count));
                bool inspectedEndpoint = false;
                for (uint i = 0; i < count; i++) {
                    IDevice device = null;
                    object managerObject = null;
                    ISessionEnumerator sessions = null;
                    try {
                        Marshal.ThrowExceptionForHR(endpoints.Item(i, out device));
                        var iid = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
                        Marshal.ThrowExceptionForHR(device.Activate(ref iid, 23, IntPtr.Zero, out managerObject));
                        Marshal.ThrowExceptionForHR(((ISessionManager)managerObject).GetSessionEnumerator(out sessions));
                        int sessionCount;
                        Marshal.ThrowExceptionForHR(sessions.GetCount(out sessionCount));
                        inspectedEndpoint = true;
                        for (int j = 0; j < sessionCount; j++) {
                            object session = null;
                            try {
                                Marshal.ThrowExceptionForHR(sessions.GetSession(j, out session));
                                var control = session as ISessionControl2;
                                if (control == null) continue;
                                uint pid;
                                Marshal.ThrowExceptionForHR(control.GetProcessId(out pid));
                                if (!ids.Contains(pid)) continue;
                                int state;
                                Marshal.ThrowExceptionForHR(control.GetState(out state));
                                result.matchedSessions++;
                                result.active |= state == 1;
                                var meter = session as IAudioMeter;
                                float peak;
                                if (state == 1 && meter != null && meter.GetPeakValue(out peak) >= 0) {
                                    result.meteredSessions++;
                                    result.peak = Math.Max(result.peak, peak);
                                }
                            } catch (COMException) { }
                            finally { Release(session); }
                        }
                    } catch (COMException ex) { result.error = ex.Message; }
                    finally { Release(sessions); Release(managerObject); Release(device); }
                }
                result.available = inspectedEndpoint;
            } catch (Exception ex) { result.error = ex.Message; }
            finally { Release(endpoints); Release(devices); }
            return result;
        }
    }
}
