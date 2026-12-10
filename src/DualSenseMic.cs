using System;
using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DS5WD
{
    /// <summary>
    /// DualSense 内置麦克风控制模块：
    ///   1. 接管手柄底部 Mute 按键，按下切换静音并同步点亮/熄灭橙色静音指示灯；
    ///   2. 可选“潜行声控诱饵”（未静音且步行非载具时，对着手柄轻吹一口气或打响指越过阈值，
    ///      自动触发诱饵/提示动作并给一声极轻的手指确认微震）；
    ///   3. 自动防串音避让：手柄扬声器发声或音圈强震后 280ms 内自动屏蔽触发，杜绝误判。
    /// </summary>
    public sealed class DualSenseMic : IDisposable
    {
        readonly DualSenseHid _hid;
        readonly HapticEngine _haptics;
        readonly Stopwatch _clock = Stopwatch.StartNew();

        WasapiCapture _capture;
        MMDevice _device;

        bool _prevMuteBtn;
        long _lastTriggerMs = long.MinValue / 2;
        volatile float _peakLevel;

        public bool IsRunning { get; private set; }
        public bool IsMuted { get; private set; }
        public string DeviceName { get; private set; } = "";
        public string LastError { get; private set; } = "";

        /// <summary>是否启用潜行吹气/响指声控诱饵（可在 config.ini 开关）。</summary>
        public bool VoiceLureEnabled = true;

        /// <summary>触发声压阈值（0.05–0.90，默认 0.24 过滤环境底噪，轻吹/响指即可触发）。</summary>
        public float TriggerThreshold = 0.24f;

        /// <summary>两次触发最小冷却（毫秒）。</summary>
        public int CooldownMs = 1800;

        /// <summary>触发声控诱饵时的回调（由主程序决定发送诱饵键或微震确认）。</summary>
        public Action OnVoiceLureTriggered;

        public float CurrentLevel => _peakLevel;

        public DualSenseMic(DualSenseHid hid, HapticEngine haptics)
        {
            _hid = hid;
            _haptics = haptics;
        }

        public bool Open()
        {
            try
            {
                var en = new MMDeviceEnumerator();
                MMDevice target = null;
                foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                {
                    string name;
                    try { name = d.FriendlyName; } catch { continue; }
                    if (name.IndexOf("DualSense", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("Wireless Controller", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        target = d;
                        break;
                    }
                }

                if (target == null)
                {
                    LastError = "未找到 DualSense 麦克风端点";
                    return false;
                }

                _device = target;
                DeviceName = target.FriendlyName;
                _capture = new WasapiCapture(target);
                _capture.DataAvailable += OnMicData;
                _capture.StartRecording();
                IsRunning = true;

                SyncMuteLed();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>由 HID 输入线程喂入 Mute 按键状态，检测边沿切换静音和橙色灯。</summary>
        public void UpdateMuteButton(bool mutePressed)
        {
            if (mutePressed && !_prevMuteBtn)
            {
                IsMuted = !IsMuted;
                SyncMuteLed();
                // 极轻的拨动反馈，提示静音切换成功
                _haptics?.Vibrate(0.08f, 0.08f, 22, IsMuted ? 160f : 320f);
            }
            _prevMuteBtn = mutePressed;
        }

        void SyncMuteLed()
        {
            try { _hid?.SetMicMuteLed(IsMuted); } catch { }
            try
            {
                if (_device?.AudioEndpointVolume != null)
                    _device.AudioEndpointVolume.Mute = IsMuted;
            }
            catch { }
        }

        /// <summary>由主循环检查是否满足声控诱饵触发条件（仅游戏前台、步行、未静音）。</summary>
        public void Tick(bool canTrigger)
        {
            if (!IsRunning || !VoiceLureEnabled || IsMuted || !canTrigger) return;

            long now = _clock.ElapsedMilliseconds;
            if (now - _lastTriggerMs < CooldownMs) return;

            // 防串音避让：手柄扬声器刚播过音或音圈刚强震后的 280ms 内不检测麦克风
            if (_haptics != null && _haptics.MsSinceLastStrongOutput() < 280)
                return;

            if (_peakLevel >= TriggerThreshold)
            {
                _lastTriggerMs = now;
                _peakLevel = 0f;
                // 极轻的电子确认微震，告诉玩家声控诱饵已发出
                _haptics?.Vibrate(0.10f, 0.16f, 32, 360f);
                try { OnVoiceLureTriggered?.Invoke(); } catch { }
            }
        }

        void OnMicData(object sender, WaveInEventArgs e)
        {
            try
            {
                if (IsMuted) { _peakLevel = 0f; return; }
                var fmt = _capture.WaveFormat;
                int bps = fmt.BitsPerSample / 8;
                int ch = Math.Max(1, fmt.Channels);
                int stride = bps * ch;
                int frames = e.BytesRecorded / stride;
                if (frames <= 0) return;

                double sumSq = 0;
                for (int i = 0; i < frames; i++)
                {
                    int off = i * stride;
                    float s = 0f;
                    if (fmt.Encoding == WaveFormatEncoding.IeeeFloat || fmt.BitsPerSample == 32)
                        s = BitConverter.ToSingle(e.Buffer, off);
                    else if (fmt.BitsPerSample == 16)
                        s = BitConverter.ToInt16(e.Buffer, off) / 32768f;
                    sumSq += s * s;
                }

                float rms = (float)Math.Sqrt(sumSq / frames);
                // 缓慢衰减保持，便于主线程 16ms 轮询抓到瞬时吹气/响指峰值
                _peakLevel = Math.Max(rms, _peakLevel * 0.72f);
            }
            catch { }
        }

        public void Dispose()
        {
            IsRunning = false;
            try { _capture?.StopRecording(); } catch { }
            try { _capture?.Dispose(); } catch { }
            try { _hid?.SetMicMuteLed(false); } catch { }
            _capture = null;
            _device = null;
        }
    }
}
