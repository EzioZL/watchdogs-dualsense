using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Generic;

namespace DS5WD
{
    /// <summary>
    /// DualSense / DualSense Edge USB HID 通道（输出报告 0x02）。
    ///
    /// 【永久兼容红线 — 详见根目录 AGENTS.md】
    ///   1. 同时支持普通 DualSense (PID=0x0CE6, OutLen=48) 与 DualSense Edge (PID=0x0DF2, OutLen=64)；
    ///      必须按设备真实 caps.OutputReportByteLength 写入，严禁写死 64 字节或按 "col01" 路径硬过滤！
    ///   2. 同时支持 USB 有线、树莓派 Pico 2 W (DS5Dongle) 与 HauteAdapter 无线桥接器；
    ///      保持独立双句柄读写（支持单句柄回退）+ 0x05 出厂/固件预标定 IMU 读取。
    /// </summary>
    public sealed class DualSenseHid : IDisposable
    {
        const int VID_SONY = 0x054C;
        const int PID_DUALSENSE = 0x0CE6;
        const int PID_DUALSENSE_EDGE = 0x0DF2;
        const ushort HID_USAGE_PAGE_GENERIC = 0x0001;
        const ushort HID_USAGE_GAMEPAD = 0x0005;

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)] static extern bool HidD_GetAttributes(IntPtr h, out HIDD_ATTRIBUTES a);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)] static extern bool HidD_GetProductString(IntPtr h, StringBuilder b, int len);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr ppd);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr ppd);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr ppd, out HIDP_CAPS caps);
        [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(IntPtr h, byte[] reportBuffer, int reportBufferLength);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA did);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA did, IntPtr det, int size, out int req, IntPtr dev);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFile(string n, uint acc, uint share, IntPtr sa, uint disp, uint fl, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadFile(IntPtr h, byte[] buf, int n, out int read, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(IntPtr h, byte[] buf, int n, out int written, IntPtr ov);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool CancelIoEx(IntPtr h, IntPtr ov);

        [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, VersionNumber; }
        [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        IntPtr _readHandle = new IntPtr(-1);
        IntPtr _writeHandle = new IntPtr(-1);
        readonly object _writeLock = new object();
        byte[] _out = new byte[64];
        int _inputReportLen = 64;
        int _outputReportLen = 64;
        int _featureReportLen = 64;

        public bool IsOpen => _readHandle != new IntPtr(-1) && _writeHandle != new IntPtr(-1);
        public int ProductId { get; private set; }
        public string ProductName { get; private set; } = "";
        public int InputReportLength => _inputReportLen;
        public int OutputReportLength => _outputReportLen;
        public int FeatureReportLength => _featureReportLen;
        public string LastError { get; private set; } = "";

        /// <summary>DualSense / DualSense Edge 出厂 IMU 陀螺仪校准参数（Feature Report 0x05）。</summary>
        public struct ImuCalibration
        {
            public bool FromFactory;
            public bool FirmwarePreCalibrated;
            public short GyroPitchBias;
            public short GyroYawBias;
            public short GyroRollBias;
            public float GyroPitchDegPerLsb;
            public float GyroYawDegPerLsb;
            public float GyroRollDegPerLsb;

            public static ImuCalibration Default => new ImuCalibration
            {
                FromFactory = false,
                FirmwarePreCalibrated = false,
                GyroPitchBias = 0,
                GyroYawBias = 0,
                GyroRollBias = 0,
                // DualSense 标准满量程 ±2000 deg/s → 2000 / 32768 ≈ 0.061035 deg/s per LSB
                GyroPitchDegPerLsb = 2000f / 32768f,
                GyroYawDegPerLsb   = 2000f / 32768f,
                GyroRollDegPerLsb  = 2000f / 32768f,
            };
        }

        public sealed class HidDeviceDiag
        {
            public string Path = "";
            public ushort VendorId;
            public ushort ProductId;
            public string ProductName = "";
            public ushort UsagePage;
            public ushort Usage;
            public ushort InputReportLength;
            public ushort OutputReportLength;
            public bool ProbeOk;
            public int ProbeError;
            public bool CapsOk;
            public bool CanOpenReadWrite;
            public int OpenRwError;
            public bool IsMatch;
            public string Note = "";
        }

        // 输出报告偏移（依据 linux hid-playstation.c dualsense_output_report_usb）
        const int O_ID = 0, O_FLAG0 = 1, O_FLAG1 = 2;
        const int O_MOTOR_R = 3, O_MOTOR_L = 4;
        const int O_HP_VOL = 5, O_SPK_VOL = 6, O_MIC_VOL = 7, O_AUDIO_CTL = 8, O_MUTE_LED = 9, O_POWERSAVE = 10;
        const int O_R2 = 11, O_L2 = 22;
        const int O_FLAG2 = 39, O_LB_SETUP = 42, O_BRIGHT = 43, O_PLAYER = 44;
        const int O_AUDIO_CTL2 = 38;
        const int O_RED = 45, O_GREEN = 46, O_BLUE = 47;

        static bool IsSupportedDualSensePid(ushort pid) => pid == PID_DUALSENSE || pid == PID_DUALSENSE_EDGE;
        // 标准 DualSense (0x0CE6) USB 输出报告 0x02 为 48 字节，DualSense Edge (0x0DF2) 为 64 字节（所有字段均在 0..47 内）
        static bool IsSupportedUsbOutputLen(ushort len) => len >= 48 && len <= 64;

        /// <summary>枚举本机所有 Sony (VID=0x054C) HID 接口并返回详细诊断信息（不持有句柄）。</summary>
        public static List<HidDeviceDiag> EnumerateSonyHidDiagnostics(bool testReadWrite = true)
        {
            var list = new List<HidDeviceDiag>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == IntPtr.Zero || set.ToInt64() == -1) return list;

            try
            {
                var did = new SP_DEVICE_INTERFACE_DATA();
                did.cbSize = Marshal.SizeOf(did);

                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, i, ref did); i++)
                {
                    int req;
                    SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req <= 0) continue;

                    IntPtr buf = Marshal.AllocHGlobal(req);
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    try
                    {
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref did, buf, req, out req, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni((IntPtr)(buf.ToInt64() + 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        bool pathLooksSony = path.IndexOf("054c", StringComparison.OrdinalIgnoreCase) >= 0;
                        IntPtr probe = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                        int probeErr = Marshal.GetLastWin32Error();
                        if (probe.ToInt64() == -1)
                        {
                            if (pathLooksSony)
                            {
                                list.Add(new HidDeviceDiag
                                {
                                    Path = path,
                                    ProbeOk = false,
                                    ProbeError = probeErr,
                                    Note = $"属性探测打开失败 (Win32={probeErr})"
                                });
                            }
                            continue;
                        }

                        var attr = new HIDD_ATTRIBUTES();
                        attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                        bool gotAttr = HidD_GetAttributes(probe, out attr);
                        if (!gotAttr || attr.VendorID != VID_SONY)
                        {
                            CloseHandle(probe);
                            continue;
                        }

                        var sb = new StringBuilder(256);
                        HidD_GetProductString(probe, sb, 512);

                        var diag = new HidDeviceDiag
                        {
                            Path = path,
                            VendorId = attr.VendorID,
                            ProductId = attr.ProductID,
                            ProductName = sb.ToString().Trim(),
                            ProbeOk = true
                        };

                        IntPtr ppd;
                        if (HidD_GetPreparsedData(probe, out ppd))
                        {
                            try
                            {
                                HIDP_CAPS caps;
                                const int HIDP_STATUS_SUCCESS = 0x00110000;
                                if (HidP_GetCaps(ppd, out caps) == HIDP_STATUS_SUCCESS)
                                {
                                    diag.CapsOk = true;
                                    diag.UsagePage = caps.UsagePage;
                                    diag.Usage = caps.Usage;
                                    diag.InputReportLength = caps.InputReportByteLength;
                                    diag.OutputReportLength = caps.OutputReportByteLength;
                                }
                            }
                            finally { HidD_FreePreparsedData(ppd); }
                        }
                        CloseHandle(probe);

                        if (!IsSupportedDualSensePid(diag.ProductId))
                        {
                            diag.Note = $"非 DualSense PID (0x{diag.ProductId:X4})";
                        }
                        else if (!diag.CapsOk)
                        {
                            diag.Note = "HidP_GetCaps 失败";
                        }
                        else if (diag.UsagePage != HID_USAGE_PAGE_GENERIC || diag.Usage != HID_USAGE_GAMEPAD)
                        {
                            diag.Note = $"非主手柄集合 (UsagePage=0x{diag.UsagePage:X4}, Usage=0x{diag.Usage:X4})";
                        }
                        else if (diag.OutputReportLength == 78)
                        {
                            diag.Note = "蓝牙 HID 模式 (OutLen=78)，请改用 USB 线直连以启用完整触觉与扬声器";
                        }
                        else if (!IsSupportedUsbOutputLen(diag.OutputReportLength))
                        {
                            diag.Note = $"非常规输出报告长度 (OutLen={diag.OutputReportLength})";
                        }
                        else
                        {
                            diag.IsMatch = true;
                            diag.Note = $"匹配 USB DualSense 主接口 (OutLen={diag.OutputReportLength})";
                        }

                        if (testReadWrite && diag.IsMatch)
                        {
                            IntPtr rw = CreateFile(path, 0x80000000 | 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                            diag.OpenRwError = Marshal.GetLastWin32Error();
                            if (rw.ToInt64() != -1)
                            {
                                diag.CanOpenReadWrite = true;
                                CloseHandle(rw);
                            }
                            else
                            {
                                diag.Note += $"；但读写打开被拒 (Win32={diag.OpenRwError}，可能被独占占用)";
                            }
                        }

                        list.Add(diag);
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }

            return list;
        }

        /// <summary>找到并打开 DualSense / DualSense Edge USB 主 HID 手柄集合（兼容单集合与多集合 col01）。</summary>
        public bool Open()
        {
            LastError = "";
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == IntPtr.Zero || set.ToInt64() == -1)
            {
                LastError = $"SetupDiGetClassDevs 失败 (Win32={Marshal.GetLastWin32Error()})";
                return false;
            }

            try
            {
                var did = new SP_DEVICE_INTERFACE_DATA();
                did.cbSize = Marshal.SizeOf(did);
                int sonySeen = 0;
                int btSeen = 0;
                int openDeniedErr = 0;

                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, i, ref did); i++)
                {
                    int req;
                    SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req <= 0) continue;

                    IntPtr buf = Marshal.AllocHGlobal(req);
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    try
                    {
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref did, buf, req, out req, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni((IntPtr)(buf.ToInt64() + 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        IntPtr probe = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                        if (probe.ToInt64() == -1) continue;

                        var attr = new HIDD_ATTRIBUTES();
                        attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                        bool gotAttr = HidD_GetAttributes(probe, out attr);

                        bool isGamepadUsb = false;
                        int matchedInLen = 64;
                        int matchedOutLen = 64;
                        int matchedFeatLen = 64;
                        var sb = new StringBuilder(256);
                        if (gotAttr && attr.VendorID == VID_SONY)
                        {
                            sonySeen++;
                            if (IsSupportedDualSensePid(attr.ProductID))
                            {
                                HidD_GetProductString(probe, sb, 512);
                                IntPtr ppd;
                                if (HidD_GetPreparsedData(probe, out ppd))
                                {
                                    try
                                    {
                                        HIDP_CAPS caps;
                                        const int HIDP_STATUS_SUCCESS = 0x00110000;
                                        if (HidP_GetCaps(ppd, out caps) == HIDP_STATUS_SUCCESS
                                            && caps.UsagePage == HID_USAGE_PAGE_GENERIC
                                            && caps.Usage == HID_USAGE_GAMEPAD)
                                        {
                                            if (IsSupportedUsbOutputLen(caps.OutputReportByteLength))
                                            {
                                                isGamepadUsb = true;
                                                matchedInLen = caps.InputReportByteLength > 0 ? caps.InputReportByteLength : 64;
                                                matchedOutLen = caps.OutputReportByteLength;
                                                matchedFeatLen = caps.FeatureReportByteLength > 0 ? caps.FeatureReportByteLength : 64;
                                            }
                                            else if (caps.OutputReportByteLength == 78)
                                                btSeen++;
                                        }
                                    }
                                    finally { HidD_FreePreparsedData(ppd); }
                                }
                            }
                        }
                        CloseHandle(probe);

                        if (!isGamepadUsb) continue;

                        // 拆分独立读/写句柄（均开启 FILE_SHARE_READ|FILE_SHARE_WRITE）：
                        // 彻底消除 600Hz 输入线程 ReadFile 与主线程 50ms 灯条/扳机 WriteFile 在同步单句柄上的内核串行阻塞！
                        IntPtr wHandle = CreateFile(path, 0x80000000 | 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                        if (wHandle.ToInt64() == -1)
                        {
                            openDeniedErr = Marshal.GetLastWin32Error();
                            continue;
                        }
                        IntPtr rHandle = CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                        if (rHandle.ToInt64() == -1)
                        {
                            // 回退：若驱动不允许双句柄，共用同一句柄
                            rHandle = wHandle;
                        }
                        _writeHandle = wHandle;
                        _readHandle = rHandle;

                        _inputReportLen = matchedInLen;
                        _outputReportLen = matchedOutLen;
                        _featureReportLen = matchedFeatLen;
                        ProductId = attr.ProductID;
                        string name = sb.ToString().Trim();
                        ProductName = !string.IsNullOrEmpty(name)
                            ? name
                            : (attr.ProductID == PID_DUALSENSE_EDGE
                                ? "DualSense Edge Wireless Controller"
                                : "DualSense Wireless Controller");
                        return true;
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }

                if (openDeniedErr != 0)
                    LastError = $"找到 USB DualSense 但读写打开失败 (Win32={openDeniedErr}，可能被 DSX/HidHide/Steam 独占)";
                else if (btSeen > 0)
                    LastError = "检测到 DualSense 处于蓝牙模式 (OutLen=78)，当前需要 USB 有线直连";
                else if (sonySeen > 0)
                    LastError = $"发现 {sonySeen} 个 Sony HID 接口，但未匹配到 USB DualSense 主手柄接口";
                else
                    LastError = "未在系统 HID 列表中发现任何 Sony (VID=0x054C) 设备";
                return false;
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        /// <summary>读取一个输入报告（阻塞，走独立读句柄，绝不被 WriteFile 阻塞）。返回 false 表示设备断开。</summary>
        public bool ReadInput(byte[] buffer, out int read)
        {
            read = 0;
            if (!IsOpen) return false;
            int len = Math.Min(buffer.Length, _inputReportLen);
            return ReadFile(_readHandle, buffer, len, out read, IntPtr.Zero);
        }

        /// <summary>
        /// 读取 DualSense / DualSense Edge 出厂 IMU 校准表（USB Feature Report 0x05，41 字节有效负载）。
        /// 遵循 Linux hid-playstation.c 规范，普通 DS5 (0x0CE6) 与 DSE (0x0DF2) 布局完全一致。
        /// 读取失败或数据异常时自动回退到标准标称系数，绝不抛异常。
        /// </summary>
        public ImuCalibration ReadImuCalibration()
        {
            var cal = ImuCalibration.Default;
            if (!IsOpen) return cal;

            try
            {
                int bufLen = Math.Max(41, _featureReportLen);
                var buf = new byte[bufLen];
                buf[0] = 0x05;
                bool ok;
                lock (_writeLock) ok = HidD_GetFeature(_writeHandle, buf, buf.Length);
                if (!ok)
                    return cal;

                static short I16(byte[] b, int off) => (short)(b[off] | (b[off + 1] << 8));

                short pitchBias  = I16(buf, 1);
                short yawBias    = I16(buf, 3);
                short rollBias   = I16(buf, 5);
                short pitchPlus  = I16(buf, 7);
                short pitchMinus = I16(buf, 9);
                short yawPlus    = I16(buf, 11);
                short yawMinus   = I16(buf, 13);
                short rollPlus   = I16(buf, 15);
                short rollMinus  = I16(buf, 17);
                short speedPlus  = I16(buf, 19);
                short speedMinus = I16(buf, 21);

                int pitchRange = pitchPlus - pitchMinus;
                int yawRange   = yawPlus - yawMinus;
                int rollRange  = rollPlus - rollMinus;

                // DualSense Edge (0x0DF2) 与新版 Sony 固件在 MCU 内部已完成出厂预标定，
                // 0x05 报告返回 Bias=(0,0,0), ±8192, Speed=(+1024, -1024)，对应 16 LSB/(deg/s) (0.0625 deg/s per LSB)。
                if (speedPlus == 1024 && speedMinus == -1024
                    && pitchRange == 16384 && yawRange == 16384 && rollRange == 16384)
                {
                    cal.FromFactory = true;
                    cal.FirmwarePreCalibrated = true;
                    cal.GyroPitchBias = pitchBias;
                    cal.GyroYawBias = yawBias;
                    cal.GyroRollBias = rollBias;
                    cal.GyroPitchDegPerLsb = 1024f / 16384f; // 0.0625 deg/s per LSB
                    cal.GyroYawDegPerLsb   = 1024f / 16384f;
                    cal.GyroRollDegPerLsb  = 1024f / 16384f;
                    return cal;
                }

                // 经典普通 DualSense (0x0CE6) 出厂逐轴标定表（speedPlus > 0 && speedMinus > 0）
                int speed2x = speedPlus + speedMinus;
                if (speed2x <= 0 || pitchRange <= 100 || yawRange <= 100 || rollRange <= 100)
                    return cal;

                float pScale = (float)speed2x / pitchRange;
                float yScale = (float)speed2x / yawRange;
                float rScale = (float)speed2x / rollRange;

                // 合理性校验（正常 DualSense 约为 0.060..0.065 deg/s per LSB）
                if (pScale < 0.02f || pScale > 0.15f
                 || yScale < 0.02f || yScale > 0.15f
                 || rScale < 0.02f || rScale > 0.15f)
                    return cal;

                cal.FromFactory = true;
                cal.GyroPitchBias = pitchBias;
                cal.GyroYawBias = yawBias;
                cal.GyroRollBias = rollBias;
                cal.GyroPitchDegPerLsb = pScale;
                cal.GyroYawDegPerLsb = yScale;
                cal.GyroRollDegPerLsb = rScale;
                return cal;
            }
            catch
            {
                return cal;
            }
        }

        void WriteLocked(byte[] report)
        {
            if (!IsOpen) return;
            int w;
            int len = Math.Min(report.Length, _outputReportLen);
            WriteFile(_writeHandle, report, len, out w, IntPtr.Zero);
        }

        byte[] NewReportLocked()
        {
            Array.Clear(_out, 0, _out.Length);
            _out[O_ID] = 0x02;
            return _out;
        }

        /// <summary>设置灯条颜色。brightness: 0=高 1=中 2=低</summary>
        public void SetLightbar(byte r, byte g, byte b, byte brightness = 0)
        {
            lock (_writeLock)
            {
                var o = NewReportLocked();
                o[O_FLAG1] = 0x04;   // lightbar control enable
                o[O_FLAG2] = 0x02;   // lightbar setup control
                o[O_BRIGHT] = brightness;
                o[O_RED] = r; o[O_GREEN] = g; o[O_BLUE] = b;
                WriteLocked(o);
            }
        }

        bool _ledsUnlocked;

        /// <summary>解除 DualSense / DualSense Edge 上电默认的 LED 动画锁定，使玩家白灯与灯带完全受控。</summary>
        public void UnlockLeds()
        {
            lock (_writeLock)
            {
                if (!IsOpen || _ledsUnlocked) return;
                UnlockLedsLocked();
            }
        }

        void UnlockLedsLocked()
        {
            if (!IsOpen || _ledsUnlocked) return;
            _ledsUnlocked = true;
            var o = NewReportLocked();
            o[O_FLAG1] = 0x08; // DS_OUTPUT_VALID_FLAG1_RELEASE_LEDS
            o[O_FLAG2] = 0x02; // DS_OUTPUT_VALID_FLAG2_LIGHTBAR_SETUP_CONTROL_ENABLE
            o[O_LB_SETUP] = 0x02; // LIGHTBAR_SETUP_LIGHT_OUT（结束开机呼吸动画，交出控制权）
            WriteLocked(o);
        }

        /// <summary>
        /// 同包下发 RGB 灯带 + 底部白色 Player LEDs。
        /// 关键修复：O_FLAG2 必须置位 0x01 (LED_BRIGHTNESS_CONTROL_ENABLE)，
        /// 不能每帧置 0x02 且把 O_LB_SETUP 留成 0（那会压制 DualSense Edge 底部白灯！）。
        /// </summary>
        public void SetLightbarAndPlayerLeds(byte r, byte g, byte b, byte brightness, byte playerLedMask)
        {
            lock (_writeLock)
            {
                if (!_ledsUnlocked) UnlockLedsLocked();
                var o = NewReportLocked();
                o[O_FLAG1] = 0x04 | 0x10; // LIGHTBAR_CONTROL_ENABLE | PLAYER_INDICATOR_CONTROL_ENABLE
                o[O_FLAG2] = 0x01;        // LED_BRIGHTNESS_CONTROL_ENABLE（确保底部白灯以最高亮度点亮）
                o[O_BRIGHT] = brightness; // 0=高亮度 1=中 2=低
                o[O_PLAYER] = (byte)((playerLedMask & 0x1F) | 0x20); // bit5=立即生效不淡入
                o[O_RED] = r; o[O_GREEN] = g; o[O_BLUE] = b;
                WriteLocked(o);
            }
        }

        /// <summary>设置玩家指示灯（5 个白点，bit0 最左）。</summary>
        public void SetPlayerLeds(byte mask)
        {
            lock (_writeLock)
            {
                var o = NewReportLocked();
                o[O_FLAG1] = 0x10;   // player indicator control
                o[O_PLAYER] = (byte)(mask | 0x20); // 0x20 = 立即生效不淡入
                WriteLocked(o);
            }
        }

        /// <summary>设置底部 Mute 按钮橙色静音灯（0=灭，1=常亮，2=呼吸）。</summary>
        public void SetMicMuteLed(bool muted)
        {
            lock (_writeLock)
            {
                var o = NewReportLocked();
                o[O_FLAG1] = 0x01; // MIC_MUTE_LED_CONTROL_ENABLE
                o[O_MUTE_LED] = muted ? (byte)0x01 : (byte)0x00;
                WriteLocked(o);
            }
        }

        /// <summary>设置扳机效果。mode + 最多 10 个参数。</summary>
        public void SetTrigger(bool right, byte mode, params byte[] args)
        {
            lock (_writeLock)
            {
                var o = NewReportLocked();
                o[O_FLAG0] = right ? (byte)0x04 : (byte)0x08;
                int off = right ? O_R2 : O_L2;
                o[off] = mode;
                for (int i = 0; i < args.Length && i < 10; i++) o[off + 1 + i] = args[i];
                _hasLastTrigger = false;
                WriteLocked(o);
            }
        }

        byte[] _lastR2Packet = new byte[11];
        byte[] _lastL2Packet = new byte[11];
        bool _hasLastTrigger;

        /// <summary>清空去重缓存（配置热重载时强制重发扳机参数）。</summary>
        public void InvalidateTriggerCache()
        {
            lock (_writeLock) { _hasLastTrigger = false; }
        }

        /// <summary>
        /// 同时设置两个扳机（全程原子加锁 + 按侧按需置位 O_FLAG0）：
        /// 仅在 R2 或 L2 参数确实变化时才下发对应侧标志位，
        /// 防止武装 R2 时重复重写已被手指按住的 L2 马达，也杜绝多线程下共享缓冲区竞态！
        /// </summary>
        public void SetBothTriggers(TriggerEffect right, TriggerEffect left, bool force = false)
        {
            lock (_writeLock)
            {
                var o = NewReportLocked();
                if (right != null) { o[O_R2] = right.Mode; right.CopyArgs(o, O_R2 + 1); }
                if (left != null) { o[O_L2] = left.Mode; left.CopyArgs(o, O_L2 + 1); }

                bool r2Changed = force || !_hasLastTrigger;
                bool l2Changed = force || !_hasLastTrigger;
                if (!r2Changed)
                {
                    for (int i = 0; i < 11; i++)
                    {
                        if (o[O_R2 + i] != _lastR2Packet[i]) { r2Changed = true; break; }
                    }
                }
                if (!l2Changed)
                {
                    for (int i = 0; i < 11; i++)
                    {
                        if (o[O_L2 + i] != _lastL2Packet[i]) { l2Changed = true; break; }
                    }
                }

                if (!r2Changed && !l2Changed) return;

                byte flag0 = 0;
                if (r2Changed) flag0 |= 0x04;
                if (l2Changed) flag0 |= 0x08;
                o[O_FLAG0] = flag0;

                for (int i = 0; i < 11; i++)
                {
                    _lastR2Packet[i] = o[O_R2 + i];
                    _lastL2Packet[i] = o[O_L2 + i];
                }
                _hasLastTrigger = true;
                WriteLocked(o);
            }
        }

        /// <summary>兼容震动（ERM 模式）。strength 0-255。</summary>
        public void SetRumble(byte right, byte left)
        {
            lock (_writeLock)
            {
                var o = NewReportLocked();
                o[O_FLAG0] = 0x03; // 0x01 + 0x02：允许震动优雅结束并恢复音频触觉
                o[O_MOTOR_R] = right;
                o[O_MOTOR_L] = left;
                WriteLocked(o);
            }
        }

        /// <summary>停止扳机效果（不发 0x03 传统震动位，避免锁死 USB 音频触觉通道）。</summary>
        public void ResetEffects()
        {
            lock (_writeLock)
            {
                var o = NewReportLocked();
                o[O_FLAG0] = 0x0C; // 仅控制左右扳机释放
                o[O_R2] = 0x05;
                o[O_L2] = 0x05;
                _hasLastTrigger = false;
                WriteLocked(o);
            }
        }

        /// <summary>
        /// 显式解除 HID 传统马达占用，将音圈交还给 USB 4 声道音频流（ch2/ch3）。
        /// 注意：绝不能发 FLAG0 = 0x01|0x02 (0x03) 且 motor=0，那会把音圈锁死在静音传统震动模式。
        /// </summary>
        public void ReleaseRumbleToAudioHaptics()
        {
            lock (_writeLock)
            {
                var o = NewReportLocked();
                o[O_FLAG0] = 0x02; // 仅 HAPTICS_SELECT，不置位 COMPATIBLE_VIBRATION (0x01)
                o[O_MOTOR_R] = 0;
                o[O_MOTOR_L] = 0;
                WriteLocked(o);
            }
        }

        /// <summary>
        /// 配置手柄扬声器与音频路由，同时确保不抢占 USB 音频触觉通道（ch2/ch3）。
        /// </summary>
        public void SetSpeakerVolume(byte vol, bool enableSpeaker = true, byte preampGain = 7)
        {
            lock (_writeLock)
            {
                var o = NewReportLocked();

                // 依据 linux hid-playstation.c & dualsense-c：
                //   不置位 BIT(0) COMPATIBLE_VIBRATION，防止固件把音圈锁死在 HID 传统马达模式！
                //   FLAG0 BIT(4) = 0x10 HEADPHONE_VOLUME_ENABLE
                //   FLAG0 BIT(5) = 0x20 SPEAKER_VOLUME_ENABLE
                //   FLAG0 BIT(7) = 0x80 AUDIO_CONTROL_ENABLE
                //   FLAG1 BIT(1) = 0x02 POWER_SAVE_CONTROL_ENABLE（确保音频与触觉未被静音）
                //   FLAG1 BIT(7) = 0x80 AUDIO_CONTROL2_ENABLE（扬声器前置放大增益）
                o[O_FLAG0] = 0x10 | 0x20 | 0x80;
                o[O_FLAG1] = 0x02 | 0x80;

                o[O_HP_VOL] = 0x7F;  // 保持音频总线非静音
                o[O_SPK_VOL] = vol;
                o[O_AUDIO_CTL] = enableSpeaker ? (byte)0x30 : (byte)0x00;
                o[O_POWERSAVE] = 0x00; // 不静音音频/触觉
                o[O_AUDIO_CTL2] = (byte)(preampGain & 0x07);
                WriteLocked(o);
            }
        }

        public void Dispose()
        {
            if (IsOpen)
            {
                try { ResetEffects(); SetLightbar(0, 0, 0); } catch { }
                IntPtr r = _readHandle;
                IntPtr w = _writeHandle;
                _readHandle = new IntPtr(-1);
                _writeHandle = new IntPtr(-1);
                if (r.ToInt64() != -1 && r != w)
                {
                    try { CancelIoEx(r, IntPtr.Zero); } catch { }
                    try { CloseHandle(r); } catch { }
                }
                if (w.ToInt64() != -1)
                    try { CloseHandle(w); } catch { }
            }
        }
    }

    /// <summary>一个自适应扳机效果：模式字节 + 最多 10 个参数。</summary>
    public sealed class TriggerEffect
    {
        public byte Mode;
        public byte[] Args = new byte[10];

        public static TriggerEffect Off() => new TriggerEffect { Mode = 0x05 };
        public static TriggerEffect Clear() => new TriggerEffect { Mode = 0x00 };

        /// <summary>连续阻力：从 start 位置开始，力度 force。start 0-238，force 0-255。</summary>
        public static TriggerEffect ContinuousResistance(byte start, byte force)
        {
            var e = new TriggerEffect { Mode = 0x01 };
            e.Args[0] = start;
            e.Args[1] = force;
            return e;
        }

        /// <summary>阻力段 + 回弹：在 [start,end] 之间给阻力，越过则释放。</summary>
        public static TriggerEffect ResistanceSection(byte start, byte end, byte force)
        {
            var e = new TriggerEffect { Mode = 0x02 };
            e.Args[0] = start;
            e.Args[1] = end;
            e.Args[2] = force;
            return e;
        }

        /// <summary>进入阻力区后震动：模拟机枪/连发。</summary>
        public static TriggerEffect VibrationAfterResistance(byte freq, byte strength, byte startPos)
        {
            var e = new TriggerEffect { Mode = 0x06 };
            e.Args[0] = freq;
            e.Args[1] = strength;
            e.Args[2] = startPos;
            return e;
        }

        /// <summary>
        /// 硬件原生十段式分区阻力反馈（DualSense Opcode 0x21）：
        ///   · strengths10：10 个行程区间的阻力等级（0=无阻力，1–7=硬件阻尼由轻到重）；
        ///   · 直接在手柄 MCU 内执行，零 USB 轮询延迟，适合打造 GTA6 风格两段式油门踏板！
        /// </summary>
        public static TriggerEffect FeedbackZones(byte[] strengths10)
        {
            var e = new TriggerEffect { Mode = 0x21 };
            if (strengths10 == null || strengths10.Length < 10) return e;

            ushort mask = 0;
            uint packed = 0;
            for (int i = 0; i < 10; i++)
            {
                byte s = strengths10[i];
                if (s > 0)
                {
                    mask |= (ushort)(1 << i);
                    uint val = (uint)Math.Min(7, s - 1); // 协议内 0..7 对应 1..8 级力度
                    packed |= (val & 0x07u) << (i * 3);
                }
            }

            e.Args[0] = (byte)(mask & 0xFF);
            e.Args[1] = (byte)((mask >> 8) & 0xFF);
            e.Args[2] = (byte)(packed & 0xFF);
            e.Args[3] = (byte)((packed >> 8) & 0xFF);
            e.Args[4] = (byte)((packed >> 16) & 0xFF);
            e.Args[5] = (byte)((packed >> 24) & 0xFF);
            return e;
        }

        /// <summary>十段分区反馈（兼容旧签名）。</summary>
        public static TriggerEffect PerZone(byte[] strengths10) => FeedbackZones(strengths10);

        /// <summary>
        /// 硬件原生十段式分区震动（DualSense 官方 Opcode 0x26 / MultiplePositionVibration）：
        ///   · amplitudes10：10 个行程区间（0%..100%）各自的振幅等级（0=不震，1–8=由极轻到强）；
        ///   · frequencyHz：全局震动频率（Hz，1–255）；
        ///   · 仅对激活区间输出微震动、无硬顶手阻力，且可让最后区间（Zone 9，90%–100%）为 0，实现按到最大自动停震！
        /// </summary>
        public static TriggerEffect VibrationZones(byte[] amplitudes10, byte frequencyHz)
        {
            if (frequencyHz == 0 || amplitudes10 == null || amplitudes10.Length < 10)
                return Off();

            ushort mask = 0;
            uint packed = 0;
            for (int i = 0; i < 10; i++)
            {
                byte a = amplitudes10[i];
                if (a > 0)
                {
                    mask |= (ushort)(1 << i);
                    uint val = (uint)Math.Min(7, a - 1); // 协议内 0..7 对应 1..8 级振幅
                    packed |= (val & 0x07u) << (i * 3);
                }
            }

            if (mask == 0) return Off();

            var e = new TriggerEffect { Mode = 0x26 };
            e.Args[0] = (byte)(mask & 0xFF);
            e.Args[1] = (byte)((mask >> 8) & 0xFF);
            e.Args[2] = (byte)(packed & 0xFF);
            e.Args[3] = (byte)((packed >> 8) & 0xFF);
            e.Args[4] = (byte)((packed >> 16) & 0xFF);
            e.Args[5] = (byte)((packed >> 24) & 0xFF);
            e.Args[6] = 0x00;
            e.Args[7] = 0x00;
            e.Args[8] = frequencyHz;
            e.Args[9] = 0x00;
            return e;
        }

        internal void CopyArgs(byte[] dest, int offset)
        {
            for (int i = 0; i < 10; i++) dest[offset + i] = Args[i];
        }
    }
}
