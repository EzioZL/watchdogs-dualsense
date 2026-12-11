using System;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace DS5WD
{
    /// <summary>
    /// DualSense 音频输出引擎。
    ///
    /// 通道布局（DualSense USB 4 声道硬件真实定义）：
    ///   ch0 = 手柄扬声器 / 耳机 左
    ///   ch1 = 手柄扬声器 / 耳机 右
    ///   ch2 = 左触觉线圈 (LRA Left)
    ///   ch3 = 右触觉线圈 (LRA Right)
    ///
    /// 关键约束（参照 GTA5 的用法）：
    ///   触觉是持续流，多轨叠加永远在跑。
    ///   扬声器只在白名单事件时短暂占用，播完立刻回到静默。
    /// </summary>
    public sealed class HapticEngine : IDisposable
    {
        public const int SampleRate = 48000;
        public const int Channels = 4;

        MMDevice _device;
        WasapiOut _out;
        WasapiDirectOut _direct;
        HapticSampleProvider _provider;
        string _deviceName = "";
        bool _started;

        public bool IsRunning => _started;
        public bool IsExclusive => _direct?.IsExclusive ?? false;
        public string DeviceName => _deviceName;
        public string LastError { get; private set; } = "";
        public WaveFormat ActiveFormat => _direct?.Format ?? _provider?.WaveFormat;

        /// <summary>手柄扬声器音量（0-255）。默认偏保守，对应 PS5 区间中下。</summary>
        public byte SpeakerVolume = 0x64;

        /// <summary>扬声器总增益，避免刺耳。</summary>
        public float SpeakerGain = 0.55f;

        /// <summary>是否启用扬声器。关掉后所有事件静默。</summary>
        public bool SpeakerEnabled = true;

        long _lastSpeakerMs = long.MinValue / 2;
        long _lastStrongOutputMs = long.MinValue / 2;
        long _speakerBusyUntilMs = long.MinValue / 2;
        int _activeSpeakerPriority = 0; // 3=手机通话/来电  2=警用无线电  1=贴身微音效
        readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>距离上次扬声器发声或强触觉输出的毫秒数（供麦克风防串音避让）。</summary>
        public long MsSinceLastStrongOutput() => _clock.ElapsedMilliseconds - _lastStrongOutputMs;

        /// <summary>
        /// 手柄喇叭优先级判定（严格遵循索尼 PS5 1W 单声道微单元与 GTA5 抢占规范）：
        ///   3 (最高) = 剧情手机来电 / 接听挂断
        ///   2 (中级) = 警用无线电调度 / 通缉状态变化
        ///   1 (基础) = 贴身微音效（黑客、切枪、心跳、低电）
        /// 高优先级占线期间，低优先级自动礼让静默，绝不在小喇叭里混成一团杂音。
        /// </summary>
        static int PriorityOf(SpeakerEvent evt)
        {
            switch (evt)
            {
                case SpeakerEvent.PhoneRing:
                case SpeakerEvent.PhoneAnswer:
                case SpeakerEvent.PhoneHangup:
                    return 3;
                case SpeakerEvent.RadioChatter:
                case SpeakerEvent.WantedGained:
                case SpeakerEvent.WantedLost:
                    return 2;
                default:
                    return 1;
            }
        }

        /// <summary>外部标记当前处于剧情电话占线窗口（例如来电期间压低警用电台）。</summary>
        public void HoldPhoneCallPriority(int durationMs = 4500)
        {
            long until = _clock.ElapsedMilliseconds + Math.Max(200, durationMs);
            if (until > _speakerBusyUntilMs || _activeSpeakerPriority < 3)
            {
                _activeSpeakerPriority = 3;
                _speakerBusyUntilMs = until;
            }
        }

        /// <summary>扬声器最小间隔，防止事件轰炸。</summary>
        public int SpeakerCooldownMs = 120;

        // PKEY_Device_InstanceId ({78c34fc8-104a-4aca-9ea4-524d52996e57}, 256)
        static readonly PropertyKey PkeyDeviceInstanceId =
            new PropertyKey(new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"), 256);

        /// <summary>
        /// 判断 WASAPI 音频端点是否属于 Sony DualSense / DualSense Edge（含 Pico 2 W DS5Dongle / HauteAdapter 无线桥接器）。
        /// 优先匹配底层 USB 硬件 ID (VID_054C + PID_0CE6/0DF2)，再匹配设备显示名关键词。
        /// </summary>
        public static bool IsDualSenseAudioDevice(MMDevice d, out bool matchedByHardwareId)
        {
            matchedByHardwareId = false;
            if (d == null) return false;

            try
            {
                var ps = d.Properties;
                if (ps != null && ps.Contains(PkeyDeviceInstanceId))
                {
                    string inst = ps[PkeyDeviceInstanceId].Value?.ToString() ?? "";
                    if (inst.IndexOf("VID_054C", StringComparison.OrdinalIgnoreCase) >= 0
                        && (inst.IndexOf("PID_0CE6", StringComparison.OrdinalIgnoreCase) >= 0
                         || inst.IndexOf("PID_0DF2", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        matchedByHardwareId = true;
                        return true;
                    }
                }
            }
            catch { }

            string name = "";
            try { name = d.FriendlyName ?? ""; } catch { }
            if (name.IndexOf("DualSense", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Wireless Controller", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("DS5Dongle", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("HauteAdapter", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            return false;
        }

        public bool Open(bool preferExclusive = false)
        {
            try
            {
                var en = new MMDeviceEnumerator();
                MMDevice target = null;
                int bestScore = -1;

                foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                {
                    if (!IsDualSenseAudioDevice(d, out bool byHwId))
                        continue;

                    int score = byHwId ? 2 : 1;
                    try
                    {
                        var mf = d.AudioClient.MixFormat;
                        if (mf.Channels == Channels) score += 10; // 优先匹配 4 声道 (扬声器 + 左右触觉音圈)
                    }
                    catch { }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        target = d;
                    }
                }

                if (target == null) { LastError = "未找到 DualSense 音频端点"; return false; }

                _device = target;
                _deviceName = target.FriendlyName;
                _provider = new HapticSampleProvider(target.AudioClient.MixFormat);
                _direct = new WasapiDirectOut(SampleRate, Channels, 20);

                // 确保端点系统音量满格且未静音（否则 Shared 模式下触觉电平会被系统音量压低）
                try
                {
                    var vol = target.AudioEndpointVolume;
                    if (vol != null)
                    {
                        Console.WriteLine("手柄端点音量：" + (vol.MasterVolumeLevelScalar * 100f).ToString("F0") + "%  静音=" + vol.Mute);
                        if (vol.MasterVolumeLevelScalar < 0.98f) vol.MasterVolumeLevelScalar = 1.0f;
                        if (vol.Mute) vol.Mute = false;
                    }
                }
                catch (Exception ve) { Console.WriteLine("音量读取失败：" + ve.Message); }

                try
                {
                    var mf2 = target.AudioClient.MixFormat;
                    string subInfo = mf2 is WaveFormatExtensible ext ? $"  sub={ext.SubFormat}" : "";
                    Console.WriteLine($"端点混音格式：{mf2.Channels}ch  {mf2.SampleRate}Hz  {mf2.BitsPerSample}bit  {mf2.Encoding}{subInfo}");
                }
                catch { }

                if (_direct.Open(target, preferExclusive))
                {
                    var af = _direct.Format;
                    Console.WriteLine($"音频流模式　：{(_direct.IsExclusive ? "Exclusive（独占直通）" : "Shared（共享混音）")}  {af.Channels}ch  {af.SampleRate}Hz  {af.BitsPerSample}bit");
                    _started = true;
                    return true;
                }
                Console.WriteLine("直写打开失败，退回 NAudio WasapiOut：" + _direct.LastError);
                _out = new WasapiOut(target, AudioClientShareMode.Shared, false, 60);
                _out.Init(_provider);
                _out.Play();
                _started = true;
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        // ── 触觉 ─────────────────────────────────────────────

        /// <summary>推一帧触觉振动到两个手柄音圈（ch2/ch3）。</summary>
        public void Vibrate(float leftGrip, float rightGrip, int durationMs, float frequencyHz = 160f)
        {
            if (!_started) return;
            if (leftGrip > 0.30f || rightGrip > 0.30f) _lastStrongOutputMs = _clock.ElapsedMilliseconds;
            if (_direct != null && _direct.IsRunning)
                _direct.AddHaptic(leftGrip, rightGrip, durationMs, frequencyHz);
            else
                _provider?.AddHaptic(leftGrip, rightGrip, durationMs, frequencyHz);
        }

        /// <summary>推一段带扫频/谐波质感的触觉脉冲到 ch2/ch3。</summary>
        public void VibrateSweep(float leftGrip, float rightGrip, int durationMs,
                                 float startHz, float endHz, float harmonic2 = 0.18f)
        {
            if (!_started) return;
            if (leftGrip > 0.30f || rightGrip > 0.30f) _lastStrongOutputMs = _clock.ElapsedMilliseconds;
            if (_direct != null && _direct.IsRunning)
                _direct.AddHaptic(leftGrip, rightGrip, durationMs, startHz, endHz, harmonic2);
            else
                _provider?.AddHaptic(leftGrip, rightGrip, durationMs, (startHz + endHz) * 0.5f);
        }

        /// <summary>推一段真实物理宽频冲击脉冲到 ch2/ch3（干脆敲击质感，无电子正弦蜂鸣）。</summary>
        public void Impulse(float leftGrip, float rightGrip, int durationMs, float centerHz = 95f, float crispness = 0.55f)
        {
            if (!_started) return;
            if (leftGrip > 0.30f || rightGrip > 0.30f) _lastStrongOutputMs = _clock.ElapsedMilliseconds;
            if (_direct != null && _direct.IsRunning)
                _direct.AddImpulse(leftGrip, rightGrip, durationMs, centerHz, crispness);
            else
                _provider?.AddHaptic(leftGrip, rightGrip, durationMs, centerHz);
        }

        /// <summary>推一段预合成 PCM 触觉波形到 ch2/ch3。</summary>
        public void PlayHapticWave(float[] left, float[] right, float gain = 1.0f)
        {
            if (!_started) return;
            if (_direct != null && _direct.IsRunning)
                _direct.AddHapticWave(left, right, gain);
        }

        /// <summary>更新连续无断点引擎与路面纹理轨（GT7 级车载震动，彻底告别“炒豆子”）。</summary>
        public void SetContinuousEngine(float engineAmp, float engineHz, float harmonic2, float harmonic3,
                                        float roadAmp, float roadRoughness)
        {
            if (!_started) return;
            if (_direct != null && _direct.IsRunning)
                _direct.SetContinuousEngine(engineAmp, engineHz, harmonic2, harmonic3, roadAmp, roadRoughness);
        }

        /// <summary>更新 GTA 6 风格驾驶 L2/R2 半程手柄本体变频微震轨（支持次谐波比例与脉冲频率）。</summary>
        public void SetPedalMicroVib(float leftAmp, float rightAmp, float freqHz, float subHarmonicMix = 0.30f, float pulseHz = 20f)
        {
            if (!_started) return;
            if (_direct != null && _direct.IsRunning)
                _direct.SetPedalMicroVib(leftAmp, rightAmp, freqHz, subHarmonicMix, pulseHz);
        }

        /// <summary>淡出关闭连续引擎轨与踏板微震轨（下车或切后台时调用）。</summary>
        public void StopContinuousEngine()
        {
            if (_direct != null && _direct.IsRunning)
            {
                _direct.SetContinuousEngine(0f, 45f, 0.2f, 0.1f, 0f, 0.3f);
                _direct.SetPedalMicroVib(0f, 0f, 95f, 0.30f, 18f);
            }
        }

        /// <summary>撞车/爆炸瞬间短暂压低背景引擎轨，让冲击感像重锤一样突出。</summary>
        public void DuckEngine(int durationMs = 260)
        {
            if (_direct != null && _direct.IsRunning)
                _direct.DuckEngine(durationMs);
        }

        /// <summary>开火触觉：右手柄为主，带一点左手的回震。</summary>
        public void Fire(int caliber)
        {
            // caliber 0=小 1=中 2=大
            switch (caliber)
            {
                case 0: Vibrate(0.30f, 0.55f, 45, 130f); break;
                case 1: Vibrate(0.45f, 0.80f, 60, 95f); break;
                default: Vibrate(0.70f, 1.00f, 95, 62f); break;
            }
        }

        // ── 扬声器（白名单） ─────────────────────────────────

        /// <summary>播放一个白名单事件音。遵循优先级总线：手机来电 > 警用电台 > 贴身微音效。</summary>
        public bool PlayEvent(SpeakerEvent evt, float scale = 1.0f)
        {
            if (!_started || !SpeakerEnabled || evt == SpeakerEvent.None) return false;

            long now = _clock.ElapsedMilliseconds;
            int prio = PriorityOf(evt);

            // 高优先级事件占线时，低优先级直接礼让，绝不叠加糊音
            if (now < _speakerBusyUntilMs && prio < _activeSpeakerPriority)
                return false;

            // 同级或低级受冷却保护；黑入交互三连音（发起→滴答→解锁）使用 30ms 短间隔，避免点按 □ 时松手解锁音被吞！
            bool isHackSeq = (evt == SpeakerEvent.HackStart || evt == SpeakerEvent.HackTick
                           || evt == SpeakerEvent.HackSuccess || evt == SpeakerEvent.HackFail);
            int minGap = isHackSeq ? 30 : SpeakerCooldownMs;
            if (prio <= _activeSpeakerPriority && now - _lastSpeakerMs < minGap)
                return false;

            var wave = SpeakerSynthesizer.Build(evt, SpeakerGain * scale);
            if (wave == null) return false;

            int durMs = (int)(wave.Length * 1000L / SampleRate);
            _lastSpeakerMs = now;
            _lastStrongOutputMs = now;
            _activeSpeakerPriority = prio;
            _speakerBusyUntilMs = now + durMs + (prio >= 3 ? 600 : 80);

            if (_direct != null && _direct.IsRunning) _direct.AddSpeaker(wave, 1.0f);
            else _provider?.AddSpeaker(wave, 1.0f);
            return true;
        }

        /// <summary>直接播放一段波形（内部用，仍受开关与冷却限制）。</summary>
        public void PlayWave(float[] mono, int cooldownOverrideMs = -1)
        {
            if (!_started || !SpeakerEnabled || mono == null) return;
            long now = _clock.ElapsedMilliseconds;
            int cd = cooldownOverrideMs >= 0 ? cooldownOverrideMs : SpeakerCooldownMs;
            if (now - _lastSpeakerMs < cd) return;
            _lastSpeakerMs = now;
            _lastStrongOutputMs = now;
            if (_direct != null && _direct.IsRunning) _direct.AddSpeaker(mono, 1.0f);
            else _provider?.AddSpeaker(mono, 1.0f);
        }

        /// <summary>流式音频路由（旧回环兼容入口）。</summary>
        public void StreamVoiceToSpeaker(float[] mono, float gain)
        {
            if (!_started || !SpeakerEnabled || mono == null || mono.Length == 0) return;
            long now = _clock.ElapsedMilliseconds;
            if (now < _speakerBusyUntilMs && _activeSpeakerPriority >= 3) return;
            _lastStrongOutputMs = now;
            if (_direct != null && _direct.IsRunning)
                _direct.PushSpeakerStream(mono, gain * SpeakerGain);
        }

        /// <summary>高保真连续语音直通流（供 zDS5AudioRouter.asi 专属来电/警用电台使用，顺序无断点零失真）。</summary>
        public void PushHiFiVoiceStream(float[] mono, float gain = 1.0f)
        {
            if (!_started || !SpeakerEnabled || mono == null || mono.Length == 0) return;
            _lastStrongOutputMs = _clock.ElapsedMilliseconds;
            if (_direct != null && _direct.IsRunning)
                _direct.PushSpeakerStream(mono, gain * Math.Max(0.75f, SpeakerGain * 1.35f));
        }

        /// <summary>调试用：不管设置直接响一声。</summary>
        public void Beep(double frequencyHz = 880, int durationMs = 80, float gain = 0.35f)
        {
            if (!_started) return;
            int n = SampleRate * durationMs / 1000;
            var buf = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / SampleRate;
                double p = (double)i / n;
                double env = Math.Min(1.0, p / 0.05) * (1.0 - p);
                buf[i] = (float)(Math.Sin(2 * Math.PI * frequencyHz * t) * env);
            }
            PlayWave(buf, 0);
        }

        /// <summary>
        /// 把扬声器开关与音量下发到手柄。
        /// 不调用这个，手柄内部扬声器会保持关闭，音频流里 ch2/ch3 就听不到。
        /// </summary>
        public void ApplySpeakerConfig(DualSenseHid hid)
        {
            if (hid == null || !hid.IsOpen) return;
            try
            {
                // 先释放可能被其他程序锁住的传统震动位，再开启内部扬声器（前级 5 档清澈温润，不推爆微单元）
                hid.ReleaseRumbleToAudioHaptics();
                hid.SetSpeakerVolume((byte)Math.Min(0x74, Math.Max((int)SpeakerVolume, 0x6C)), true, 5);
            }
            catch { }
        }

        public void Dispose()
        {
            try
            {
                _started = false;
                _direct?.Dispose();
                _out?.Stop();
                _out?.Dispose();
            }
            catch { }
            _direct = null;
            _out = null;
            _device = null;
        }
    }

    /// <summary>
    /// 4 声道样本源。
    /// 触觉环形缓冲常驻；扬声器缓冲仅在有待播音频时才有内容，
    /// 播完自动回到全零，不会把其它声音带进来。
    /// </summary>
    public sealed class HapticSampleProvider : IWaveProvider
    {
        readonly object _lock = new object();

        float[] _hapL = new float[HapticEngine.SampleRate * 2];
        float[] _hapR = new float[HapticEngine.SampleRate * 2];
        int _hapWrite, _hapRead;

        float[] _spk = new float[HapticEngine.SampleRate * 2];
        int _spkWrite, _spkRead;

        double _phaseL, _phaseR;

        public WaveFormat WaveFormat { get; }

        public HapticSampleProvider(WaveFormat src = null)
        {
            if (src != null && src.Channels == HapticEngine.Channels)
                WaveFormat = src;
            else
                WaveFormat = new WaveFormatExtensible(HapticEngine.SampleRate, 32, HapticEngine.Channels);
        }

        public void AddHaptic(float leftGrip, float rightGrip, int durationMs, float frequencyHz)
        {
            int n = HapticEngine.SampleRate * durationMs / 1000;
            if (n <= 0) return;
            double step = 2 * Math.PI * frequencyHz / HapticEngine.SampleRate;

            lock (_lock)
            {
                for (int i = 0; i < n; i++)
                {
                    double p = (double)i / n;
                    double env = Math.Min(1.0, p / 0.06) * (1.0 - Math.Pow(p, 1.6));
                    _hapL[_hapWrite] = (float)(Math.Sin(_phaseL) * env * leftGrip);
                    _hapR[_hapWrite] = (float)(Math.Sin(_phaseR) * env * rightGrip);
                    _phaseL += step;
                    _phaseR += step;
                    _hapWrite = (_hapWrite + 1) % _hapL.Length;
                    if (_hapWrite == _hapRead) _hapRead = (_hapRead + 1) % _hapL.Length;
                }
            }
        }

        public void AddSpeaker(float[] mono, float gain)
        {
            if (mono == null || mono.Length == 0) return;
            lock (_lock)
            {
                for (int i = 0; i < mono.Length; i++)
                {
                    _spk[_spkWrite] = mono[i] * gain;
                    _spkWrite = (_spkWrite + 1) % _spk.Length;
                    if (_spkWrite == _spkRead) _spkRead = (_spkRead + 1) % _spk.Length;
                }
            }
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            int frames = count / 16;
            int written = 0;

            lock (_lock)
            {
                for (int i = 0; i < frames; i++)
                {
                    float hl = 0, hr = 0, sp = 0;

                    if (_hapRead != _hapWrite)
                    {
                        hl = _hapL[_hapRead];
                        hr = _hapR[_hapRead];
                        _hapRead = (_hapRead + 1) % _hapL.Length;
                    }
                    if (_spkRead != _spkWrite)
                    {
                        sp = _spk[_spkRead];
                        _spkRead = (_spkRead + 1) % _spk.Length;
                    }

                    int o = offset + i * 16;
                    // 严格按 DualSense 硬件通道顺序：ch0/ch1=扬声器，ch2/ch3=触觉音圈
                    hl = Math.Max(-1f, Math.Min(1f, hl));
                    hr = Math.Max(-1f, Math.Min(1f, hr));

                    WriteFloat(buffer, o + 0, sp);
                    WriteFloat(buffer, o + 4, sp);
                    WriteFloat(buffer, o + 8, hl);
                    WriteFloat(buffer, o + 12, hr);
                    written += 16;
                }
            }
            return written;
        }

        static void WriteFloat(byte[] buf, int off, float v)
        {
            var bytes = BitConverter.GetBytes(v);
            buf[off] = bytes[0]; buf[off + 1] = bytes[1];
            buf[off + 2] = bytes[2]; buf[off + 3] = bytes[3];
        }
    }
}
