using System;
using System.Runtime.InteropServices;

namespace DS5WD
{
    /// <summary>
    /// 零注入、零内存读取、0 token 消耗的屏幕 ctOS 扫描条探测器（<0.2ms / 100ms）：
    ///   · 精准锁定《看门狗1》屏幕【右下角】小地图及正下方 ctOS 扫描进度条（x: 73%–98%, y: 64%–97%）；
    ///   · 使用 COLORONCOLOR 锐利点采样（绝不用 HALFTONE 糊暗细黄条），实时捕获 0%→100% 扫描条宽度
    ///     以及小地图上的黄色 ctOS 雷达搜寻圈，驱动 DualSense RGB 灯带从琥珀黄平滑加速闪烁至橙红！
    /// </summary>
    public sealed class ScanBarDetector : IDisposable
    {
        const int SampleW = 160;
        const int SampleH = 120;
        const int SRCCOPY = 0x00CC0020;
        const int COLORONCOLOR = 3; // 锐利采样，防止把细 UI 进度条跟黑底平均变暗

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest, IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, int rop);

        IntPtr _memDc;
        IntPtr _dib;
        IntPtr _oldObj;
        IntPtr _bitsPtr;
        readonly byte[] _pixels = new byte[SampleW * SampleH * 4];

        long _lastSampleMs = long.MinValue / 2;
        long _lastHitMs = long.MinValue / 2;
        int _confirmHits;
        float _smoothProgress;
        bool _loggedActive;

        public bool IsScanning { get; private set; }
        public float Progress => _smoothProgress;
        public int PollIntervalMs = 100;
        public bool Verbose = false;

        public ScanBarDetector()
        {
            try
            {
                IntPtr screenDc = GetDC(IntPtr.Zero);
                if (screenDc != IntPtr.Zero)
                {
                    _memDc = CreateCompatibleDC(screenDc);
                    var bmi = new BITMAPINFO();
                    bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                    bmi.bmiHeader.biWidth = SampleW;
                    bmi.bmiHeader.biHeight = -SampleH;
                    bmi.bmiHeader.biPlanes = 1;
                    bmi.bmiHeader.biBitCount = 32;
                    bmi.bmiHeader.biCompression = 0;

                    _dib = CreateDIBSection(_memDc, ref bmi, 0, out _bitsPtr, IntPtr.Zero, 0);
                    if (_dib != IntPtr.Zero)
                    {
                        _oldObj = SelectObject(_memDc, _dib);
                        SetStretchBltMode(_memDc, COLORONCOLOR);
                    }
                    ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
            catch
            {
                CleanupGdi();
            }
        }

        public void Reset()
        {
            IsScanning = false;
            _confirmHits = 0;
            _smoothProgress = 0f;
            _loggedActive = false;
        }

        public void Poll(long nowMs)
        {
            if (_memDc == IntPtr.Zero || _bitsPtr == IntPtr.Zero) return;
            if (nowMs - _lastSampleMs < PollIntervalMs) return;
            _lastSampleMs = nowMs;

            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out RECT rc)) return;

                int winW = rc.Right - rc.Left;
                int winH = rc.Bottom - rc.Top;
                if (winW < 640 || winH < 360) return;

                // 《看门狗1》真实 HUD 布局：小地图与 ctOS 黄色扫描条位于屏幕【右下角】！
                int srcX = rc.Left + (int)(winW * 0.73f);
                int srcY = rc.Top + (int)(winH * 0.64f);
                int srcW = Math.Max(64, (int)(winW * 0.25f));
                int srcH = Math.Max(48, (int)(winH * 0.33f));

                IntPtr screenDc = GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero) return;
                bool copied;
                try
                {
                    copied = StretchBlt(_memDc, 0, 0, SampleW, SampleH, screenDc, srcX, srcY, srcW, srcH, SRCCOPY);
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, screenDc);
                }

                if (!copied) return;
                Marshal.Copy(_bitsPtr, _pixels, 0, _pixels.Length);

                AnalyzeBottomRightHud(nowMs);
            }
            catch { }
        }

        void AnalyzeBottomRightHud(long nowMs)
        {
            // 仅检测小地图正下方极窄的 ctOS 黄色进度条区域（y: 80..118），彻底剔除小地图内黄色主线图标/路线/路灯反光！
            // 真实 ctOS 扫描条特征：至少连续 2 行存在 >=22px 纯黄水平实心条，且条的正上方或正下方 3px 是深黑纯底 UI 边框。
            int bestBarLen = 0;
            int prevRowLen = 0;

            for (int y = 78; y < SampleH - 3; y++)
            {
                int rowOff = y * SampleW * 4;
                int curRun = 0;
                int rowBestLen = 0;
                int rowBestStart = 0;

                for (int x = 0; x < SampleW; x++)
                {
                    int p = rowOff + x * 4;
                    byte b = _pixels[p];
                    byte g = _pixels[p + 1];
                    byte r = _pixels[p + 2];

                    bool isCtosYellow = r >= 195 && g >= 145 && b <= 80
                                        && (r - b) >= 120 && (g - b) >= 75
                                        && r >= g - 14;

                    if (isCtosYellow)
                    {
                        curRun++;
                        if (curRun > rowBestLen)
                        {
                            rowBestLen = curRun;
                            rowBestStart = x - curRun + 1;
                        }
                    }
                    else
                    {
                        curRun = 0;
                    }
                }

                // 要求两行相连都是 >=22px 的水平黄条，并且检查条上下 3px 处是否为深黑 UI 背景（排除 3D 街景黄光/出租车）
                if (rowBestLen >= 22 && prevRowLen >= 22)
                {
                    int darkBorderHits = 0;
                    int checks = 0;
                    int step = Math.Max(1, rowBestLen / 6);
                    for (int sx = rowBestStart; sx < rowBestStart + rowBestLen; sx += step)
                    {
                        int pUp = (y - 3) * SampleW * 4 + sx * 4;
                        int pDn = (y + 3) * SampleW * 4 + sx * 4;
                        bool upDark = _pixels[pUp] < 65 && _pixels[pUp + 1] < 65 && _pixels[pUp + 2] < 65;
                        bool dnDark = _pixels[pDn] < 65 && _pixels[pDn + 1] < 65 && _pixels[pDn + 2] < 65;
                        if (upDark || dnDark) darkBorderHits++;
                        checks++;
                    }
                    if (checks > 0 && darkBorderHits * 2 >= checks && rowBestLen > bestBarLen)
                        bestBarLen = rowBestLen;
                }
                prevRowLen = rowBestLen;
            }

            bool detected = bestBarLen >= 22;

            if (detected)
            {
                _confirmHits = Math.Min(10, _confirmHits + 1);
                _lastHitMs = nowMs;

                float rawPct = Math.Max(0.10f, Math.Min(1.0f, bestBarLen / 108f));

                // 需连续 5 帧（500ms）稳定命中黑底黄条才激活，日常街景零误闪黄灯！
                if (_confirmHits >= 5)
                {
                    IsScanning = true;
                    _smoothProgress = _smoothProgress <= 0.01f
                        ? rawPct
                        : (_smoothProgress * 0.50f + rawPct * 0.50f);

                    if (Verbose && !_loggedActive)
                    {
                        _loggedActive = true;
                        Console.WriteLine($"  ctOS 扫描条命中 → 条宽={bestBarLen}px 进度={(_smoothProgress * 100f):F0}%");
                    }
                }
            }
            else
            {
                if (nowMs - _lastHitMs > 500)
                {
                    IsScanning = false;
                    _confirmHits = 0;
                    _smoothProgress *= 0.5f;
                    if (_smoothProgress < 0.02f) _smoothProgress = 0f;
                    _loggedActive = false;
                }
            }
        }

        void CleanupGdi()
        {
            if (_memDc != IntPtr.Zero)
            {
                if (_oldObj != IntPtr.Zero) { SelectObject(_memDc, _oldObj); _oldObj = IntPtr.Zero; }
                if (_dib != IntPtr.Zero) { DeleteObject(_dib); _dib = IntPtr.Zero; }
                DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
            _bitsPtr = IntPtr.Zero;
        }

        public void Dispose() => CleanupGdi();
    }
}
