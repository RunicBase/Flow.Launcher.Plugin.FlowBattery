using System;
using System.Runtime.InteropServices;

namespace Flow.Launcher.Plugin.FlowBattery.Native
{
    internal static class NativeMethods
    {
        internal const uint DeviceNotifyCallback = 2;
        internal const uint PowerSettingChange = 0x8013;

        internal static readonly Guid BatteryPercentageRemaining =
            new Guid("A7AD8041-B45A-4CAE-87A3-EECBB468A9E1");

        internal static readonly Guid PowerSavingStatus =
            new Guid("E00958C0-C213-4ACE-AC77-FECCED2EEEA5");

        internal static readonly Guid EnergySaverStatus =
            new Guid("550E8400-E29B-41D4-A716-446655440000");

        internal enum EnergySaverState
        {
            Off = 0,
            Standard = 1,
            HighSavings = 2,
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate uint PowerNotificationCallback(
            IntPtr context,
            uint type,
            IntPtr setting);

        [StructLayout(LayoutKind.Sequential)]
        internal struct DeviceNotifySubscribeParameters
        {
            public PowerNotificationCallback Callback;
            public IntPtr Context;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PowerBroadcastSetting
        {
            public Guid PowerSetting;
            public uint DataLength;
        }

        [DllImport("kernel32.dll")]
        internal static extern bool GetSystemPowerStatus(
            out SystemPowerStatus status);

        [DllImport("powrprof.dll")]
        internal static extern uint PowerSettingRegisterNotification(
            ref Guid settingGuid,
            uint flags,
            ref DeviceNotifySubscribeParameters recipient,
            out IntPtr registrationHandle);

        [DllImport("powrprof.dll")]
        internal static extern uint PowerSettingUnregisterNotification(
            IntPtr registrationHandle);
    }
}
