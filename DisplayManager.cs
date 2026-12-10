using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace KatanaPowerToggle
{
    public class DisplayModeInfo
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public int Frequency { get; set; }
    }

    public static class DisplayManager
    {
        private const int ENUM_CURRENT_SETTINGS = -1;
        private const int DM_BITSPERPEL = 0x00040000;
        private const int DM_PELSWIDTH = 0x00080000;
        private const int DM_PELSHEIGHT = 0x00100000;
        private const int DM_DISPLAYFREQUENCY = 0x00400000;
        private const int CDS_UPDATEREGISTRY = 0x00000001;
        private const int DISP_CHANGE_SUCCESSFUL = 0;
        private const int DISP_CHANGE_RESTART = 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
            public int dmICMMethod;
            public int dmICMIntent;
            public int dmMediaType;
            public int dmDitherType;
            public int dmReserved1;
            public int dmReserved2;
            public int dmPanningWidth;
            public int dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, int dwflags, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        public static DisplayModeInfo GetCurrentMode()
        {
            DEVMODE dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (!EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref dm))
            {
                return null;
            }
            DisplayModeInfo info = new DisplayModeInfo();
            info.Width = dm.dmPelsWidth;
            info.Height = dm.dmPelsHeight;
            info.Frequency = dm.dmDisplayFrequency;
            return info;
        }

        public static List<int> GetSupportedRefreshRatesForCurrentResolution()
        {
            List<int> rates = new List<int>();
            DisplayModeInfo current = GetCurrentMode();
            if (current == null)
            {
                return rates;
            }

            DEVMODE dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            for (int i = 0; EnumDisplaySettings(null, i, ref dm); i++)
            {
                if (dm.dmPelsWidth == current.Width && dm.dmPelsHeight == current.Height)
                {
                    if (!rates.Contains(dm.dmDisplayFrequency))
                    {
                        rates.Add(dm.dmDisplayFrequency);
                    }
                }
            }
            rates.Sort();
            return rates;
        }

        public static bool SetRefreshRate(int targetHz, out string message)
        {
            DEVMODE dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (!EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref dm))
            {
                message = "Ekran modu okunamadı.";
                return false;
            }

            if (dm.dmDisplayFrequency == targetHz)
            {
                message = string.Format("{0} Hz zaten aktif", targetHz);
                return true;
            }

            int width = dm.dmPelsWidth;
            int height = dm.dmPelsHeight;
            int bpp = dm.dmBitsPerPel;

            DEVMODE candidate = new DEVMODE();
            candidate.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            bool found = false;
            for (int i = 0; EnumDisplaySettings(null, i, ref candidate); i++)
            {
                if (candidate.dmPelsWidth == width &&
                    candidate.dmPelsHeight == height &&
                    candidate.dmBitsPerPel == bpp &&
                    candidate.dmDisplayFrequency == targetHz)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                message = string.Format("{0}x{1} @ {2} Hz desteklenmiyor.", width, height, targetHz);
                return false;
            }

            dm.dmDriverExtra = 0;
            dm.dmDisplayFrequency = targetHz;
            dm.dmFields = DM_BITSPERPEL | DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;

            int result = ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
            if (result == DISP_CHANGE_SUCCESSFUL || result == DISP_CHANGE_RESTART)
            {
                message = string.Format("Ekran {0} Hz yapıldı", targetHz);
                return true;
            }

            message = string.Format("Ekran {0} Hz yapılamadı (kod: {1}).", targetHz, result);
            return false;
        }
    }
}
