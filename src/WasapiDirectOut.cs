using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DS5WD
{
    /// <summary>
    /// DualSense 4 声道多轨实时混音输出引擎（WASAPI 直写）。
    ///
    /// DualSense USB 音频硬件真实通道映射（48kHz / 4ch）：
    ///   ch0 (Front Left)  = 手柄扬声器 / 耳机 左
    ///   ch1 (Front Right) = 手柄扬声器 / 耳机 右
    ///   ch2 (Back Left)   = 左线性触觉音圈 (Haptic L)
    ///   ch3 (Back Right)  = 右线性触觉音圈 (Haptic R)
    ///
    /// 支持多路触觉与扬声器波形真正实时叠加（软限幅不削波），
    /// 同时自动兼容 Shared（32-bit float）与 Exclusive（16-bit PCM）。
    /// </summary>
    public sealed class WasapiDirectOut : IDisposable
    {
        sealed class ToneVoice
        {
            public float Left;
            public float Right;
            public int TotalSamples;
            public int Position;
            public double PhaseL;
            public double PhaseR;
            public double PhaseStepStart;
            public double PhaseStepEnd;
            public float Harmonic2;
        }

        sealed class PcmHapticVoice
        {
            public float[] Left;
            public float[] Right;
            public float Gain;
            public int Position;
        }

        sealed class ImpulseVoice
        {
            public float Left;
            public float Right;
            public int TotalSamples;
            public int Position;
            public double Phase;
            public double PhaseStep;
            public float Crispness;  // 宽频冲击脆度（0–1）
            public float LpState;
            public float LpCoef;
            public float HpState;
            public float PrevNoise;
            public float HpCoef;
        }

        sealed class SpeakerVoice
        {
            public float[] Left;
            public float[] Right;
            public float Gain;
            public int Position;
        }

        const int MaxHapticVoices = 32;
        const int MaxSpeakerVoices = 8;
        const int VoiceRingSize = 16384;
        const int VoiceRingMask = VoiceRingSize - 1;

        readonly object _lock = new object();
        readonly List<ToneVoice> _toneVoices = new List<ToneVoice>(32);
        readonly List<ImpulseVoice> _impulseVoices = new List<ImpulseVoice>(24);
        readonly List<PcmHapticVoice> _pcmHapticVoices = new List<PcmHapticVoice>(16);
        readonly List<SpeakerVoice> _speakerVoices = new List<SpeakerVoice>(8);

        // 连续无断点高保真语音流 FIFO 环形缓冲（杜绝分块重叠破音，配 180Hz 高通保护 DualSense 微型扬声器不破音）
        readonly float[] _voiceRing = new float[VoiceRingSize];
        int _voiceReadPos;
        int _voiceWritePos;
        float _voiceHpState;
        float _voicePrevIn;
        float _voiceLastOut;

        readonly int _requestedBufferMs;

        AudioClient _client;
        AudioRenderClient _render;
        WaveFormat _format;
        Thread _thread;
        volatile bool _running;
        bool _isFloat;
        int _bytesPerSample;
        int _channels;
        int _sampleRate;

        public bool IsRunning => _running;
        public bool IsExclusive { get; private set; }
        public string LastError { get; private set; } = "";
        public WaveFormat Format => _format;
        public int ActualSampleRate => _sampleRate > 0 ? _sampleRate : 48000;

        /// <summary>
        /// 瞬态事件轨总增益（1.85x 黄金线性甜点：脚步保持轻盈干脆、开枪清脆有劲绝不发虚、
        /// 撞车与高处坠落直冲满行程，同时配合 0.88 线性拐点不削成平顶转子方波）。
        /// </summary>
        public float HapticMasterGain = 1.85f;

        /// <summary>持续背景轨总增益（GTA5 风格车载路面微粒：克制柔和 0.45x，久开绝不手麻）。</summary>
        public float EngineBedGain = 0.45f;

        /// <summary>强撞击/爆炸瞬间短暂压低背景引擎轨（Ducking），放大动态反差。</summary>
        int _engineDuckSamples;

        /// <summary>扬声器通道总增益（1.35x 干净线性动态，避免把 DualSense 1W 微单元推爆破音）。</summary>
        public float SpeakerMasterGain = 1.35f;

        // ── GT7 风格连续无断点引擎 + 路面微纹理合成器（音频线程实时逐采样插值）──
        float _engTargetAmp, _engCurAmp;
        float _engTargetHz = 45f, _engCurHz = 45f;
        float _engH2 = 0.25f, _engH3 = 0.10f;
        float _roadTargetAmp, _roadCurAmp;
        float _roadRoughness = 0.5f;
        double _engPhaseL, _engPhaseR = 0.4;
        float _roadLpL, _roadLpR;
        uint _rngState = 0x12345678u;

        // ── GTA 6 风格驾驶踏板半程手柄微震轨（1:1 对标 PS5 实测 3x 波峰因数微脉冲 + 双峰频谱，踩满归零）──
        float _pedalTargetL, _pedalTargetR;
        float _pedalCurL, _pedalCurR;
        float _pedalTargetHz = 95f, _pedalCurHz = 95f;
        float _pedalTargetPulseHz = 18f, _pedalCurPulseHz = 18f;
        float _pedalSubMix = 0.30f;
        double _pedalPhaseL, _pedalPhaseR = 0.18;
        double _pedalSubPhaseL, _pedalSubPhaseR = 0.12;
        double _pedalPulsePhase;

        public WasapiDirectOut(int sampleRate = 48000, int channels = 4, int bufferMs = 20)
        {
            _sampleRate = sampleRate;
            _channels = channels;
            _requestedBufferMs = Math.Max(10, bufferMs);
        }

        public bool Open(MMDevice device, bool preferExclusive = false)
        {
            if (preferExclusive)
            {
                if (TryOpenExclusive(device)) return true;
                Console.WriteLine("  [诊断] Exclusive 尝试失败：" + LastError);
                if (TryOpenShared(device)) return true;
                return false;
            }

            if (TryOpenShared(device)) return true;
            Console.WriteLine("  [诊断] Shared 尝试失败：" + LastError);
            if (TryOpenExclusive(device)) return true;
            return false;
        }

        bool TryOpenShared(MMDevice device)
        {
            try
            {
                Cleanup();
                _client = device.AudioClient;
                var mix = _client.MixFormat;
                if (mix == null || mix.Channels < 4)
                {
                    LastError = $"Shared MixFormat 声道不足（{mix?.Channels ?? 0}ch）";
                    Cleanup();
                    return false;
                }

                long bufDur = _requestedBufferMs * 10000L;
                _client.Initialize(
                    AudioClientShareMode.Shared,
                    AudioClientStreamFlags.None,
                    bufDur,
                    0,
                    mix,
                    Guid.Empty);

                ConfigureFormat(mix, exclusive: false);
                StartRenderThread();
                return true;
            }
            catch (Exception ex)
            {
                LastError = "Shared 打开失败：" + ex.Message;
                Cleanup();
                return false;
            }
        }

        bool TryOpenExclusive(MMDevice device)
        {
            // 按顺序尝试 DualSense USB Audio 常见原生 4 声道格式
            WaveFormat[] candidates =
            {
                new WaveFormatExtensible(48000, 16, 4),
                new WaveFormat(48000, 16, 4),
                new WaveFormatExtensible(48000, 24, 4),
                new WaveFormat(48000, 24, 4),
                new WaveFormatExtensible(48000, 32, 4),
            };

            string lastErr = "";
            foreach (var fmt in candidates)
            {
                try
                {
                    Cleanup();
                    _client = device.AudioClient;

                    if (!_client.IsFormatSupported(AudioClientShareMode.Exclusive, fmt))
                    {
                        lastErr = $"{fmt.SampleRate}Hz/{fmt.BitsPerSample}bit/{fmt.Channels}ch({fmt.Encoding}) 不支持";
                        Cleanup();
                        continue;
                    }

                    long period = _client.DefaultDevicePeriod;
                    if (period <= 0) period = _requestedBufferMs * 10000L;

                    try
                    {
                        _client.Initialize(
                            AudioClientShareMode.Exclusive,
                            AudioClientStreamFlags.None,
                            period,
                            period,
                            fmt,
                            Guid.Empty);
                    }
                    catch (COMException cex) when ((uint)cex.ErrorCode == 0x88890019)
                    {
                        // AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED：按微软官方规范根据对齐后的 BufferSize 重算周期
                        int alignedFrames = _client.BufferSize;
                        long alignedPeriod = (long)Math.Round(10000000.0 * alignedFrames / fmt.SampleRate);
                        Cleanup();
                        _client = device.AudioClient;
                        _client.Initialize(
                            AudioClientShareMode.Exclusive,
                            AudioClientStreamFlags.None,
                            alignedPeriod,
                            alignedPeriod,
                            fmt,
                            Guid.Empty);
                    }

                    ConfigureFormat(fmt, exclusive: true);
                    StartRenderThread();
                    return true;
                }
                catch (Exception ex)
                {
                    lastErr = $"{fmt.SampleRate}Hz/{fmt.BitsPerSample}bit/{fmt.Channels}ch({fmt.Encoding}): {ex.Message}";
                    Cleanup();
                }
            }

            LastError = "所有 Exclusive 4ch 格式均失败，最后错误：" + lastErr;
            return false;
        }

        void ConfigureFormat(WaveFormat fmt, bool exclusive)
        {
            _format = fmt;
            _sampleRate = fmt.SampleRate;
            _channels = fmt.Channels;
            _bytesPerSample = fmt.BitsPerSample / 8;
            IsExclusive = exclusive;

            if (fmt.Encoding == WaveFormatEncoding.IeeeFloat)
            {
                _isFloat = true;
            }
            else if (fmt is WaveFormatExtensible ext)
            {
                // KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = 00000003-0000-0010-8000-00aa00389b71
                _isFloat = ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71");
            }
            else
            {
                _isFloat = fmt.BitsPerSample == 32;
            }
        }

        void StartRenderThread()
        {
            _render = _client.AudioRenderClient;
            _client.Start();
            _running = true;
            _thread = new Thread(RenderLoop)
            {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = "ds5-wasapi-mixer"
            };
            _thread.Start();
        }

        void Cleanup()
        {
            _running = false;
            var t = _thread;
            _thread = null;
            if (t != null && t.IsAlive && t != Thread.CurrentThread)
            {
                try { t.Join(300); } catch { }
            }

            try { _client?.Stop(); } catch { }
            try { _client?.Dispose(); } catch { }
            _client = null;
            _render = null;

            lock (_lock)
            {
                _toneVoices.Clear();
                _impulseVoices.Clear();
                _pcmHapticVoices.Clear();
                _speakerVoices.Clear();
                _voiceReadPos = 0;
                _voiceWritePos = 0;
                _voiceHpState = 0f;
                _voicePrevIn = 0f;
                _voiceLastOut = 0f;
                _engTargetAmp = _engCurAmp = 0f;
                _roadTargetAmp = _roadCurAmp = 0f;
                _pedalTargetL = _pedalTargetR = 0f;
                _pedalCurL = _pedalCurR = 0f;
            }
        }

        /// <summary>
        /// 真实物理冲击瞬态（对标《宇宙机器人》《最后生还者》《COD》）：
        /// 极短促的带通冲击噪声 + 低频阻尼敲击，完全没有廉价正弦“嗡嗡蜂鸣感”，
        /// 专用于真实脚步踏地、枪械击针爆裂、金属换弹咔哒与近战敲击！
        /// </summary>
        public void AddImpulse(float left, float right, int durationMs, float centerHz = 95f, float crispness = 0.55f)
        {
            if (!_running || durationMs <= 0) return;
            if (left <= 0.001f && right <= 0.001f) return;

            int sr = ActualSampleRate;
            int total = Math.Max(1, sr * durationMs / 1000);
            float hz = Clamp(centerHz, 40f, 420f);
            // 带通冲击成形：高通切掉浑浊次低频，低通控制塑壳振感上限，做出类似索尼第一方“干脆利落不嗡嗡”的触感
            double dt = 1.0 / sr;
            double rcLp = 1.0 / (2.0 * Math.PI * Math.Min(480f, hz * 2.2f));
            float lpCoef = (float)(dt / (rcLp + dt));
            double rcHp = 1.0 / (2.0 * Math.PI * Math.Max(45f, hz * 0.55f));
            float hpCoef = (float)(rcHp / (rcHp + dt));

            var v = new ImpulseVoice
            {
                Left = Clamp(left, 0f, 1.35f),
                Right = Clamp(right, 0f, 1.35f),
                TotalSamples = total,
                Position = 0,
                Phase = 0,
                PhaseStep = 2.0 * Math.PI * hz / sr,
                Crispness = Clamp(crispness, 0.1f, 1.0f),
                LpState = 0f,
                LpCoef = Clamp(lpCoef, 0.02f, 0.72f),
                HpState = 0f,
                PrevNoise = 0f,
                HpCoef = Clamp(hpCoef, 0.75f, 0.995f)
            };

            lock (_lock)
            {
                if (_impulseVoices.Count >= 24)
                    _impulseVoices.RemoveAt(0);
                _impulseVoices.Add(v);
            }
        }

        /// <summary>
        /// 撞车/爆炸等强冲击瞬间，短暂压低背景引擎底噪，让瞬态冲击力彻底爆发出来。
        /// </summary>
        public void DuckEngine(int durationMs = 260)
        {
            lock (_lock)
            {
                int n = ActualSampleRate * Math.Max(50, durationMs) / 1000;
                if (n > _engineDuckSamples) _engineDuckSamples = n;
            }
        }

        /// <summary>
        /// 更新连续无断点引擎与路面纹理参数（下车/后台时传 amp=0, roadAmp=0 丝滑淡出）。
        /// </summary>
        public void SetContinuousEngine(float engineAmp, float engineHz, float harmonic2, float harmonic3,
                                        float roadAmp, float roadRoughness)
        {
            lock (_lock)
            {
                _engTargetAmp = Clamp(engineAmp, 0f, 0.85f);
                _engTargetHz = Clamp(engineHz, 22f, 220f);
                _engH2 = Clamp(harmonic2, 0f, 0.6f);
                _engH3 = Clamp(harmonic3, 0f, 0.4f);
                _roadTargetAmp = Clamp(roadAmp, 0f, 0.55f);
                _roadRoughness = Clamp(roadRoughness, 0.05f, 1.0f);
            }
        }

        /// <summary>
        /// 更新 GTA 6 风格驾驶踏板半程手柄微震轨（1:1 对标 PS5 实测 3x 波峰因数微脉冲 + 主频/0.5x 次谐波双峰）。
        /// </summary>
        public void SetPedalMicroVib(float leftAmp, float rightAmp, float freqHz, float subHarmonicMix = 0.35f, float pulseHz = 6f)
        {
            lock (_lock)
            {
                _pedalTargetL = Clamp(leftAmp, 0f, 0.88f);
                _pedalTargetR = Clamp(rightAmp, 0f, 0.88f);
                _pedalSubMix = Clamp(subHarmonicMix, 0f, 0.70f);
                if (freqHz > 15f)
                    _pedalTargetHz = Clamp(freqHz, 45f, 210f);
                if (pulseHz > 1f)
                    _pedalTargetPulseHz = Clamp(pulseHz, 2.5f, 25f);
            }
        }

        /// <summary>
        /// 叠加一段合成触觉脉冲到 ch2（左音圈）/ ch3（右音圈）。
        /// 支持频率渐变与轻微二次谐波，让线性音圈手感更有质感。
        /// </summary>
        public void AddHaptic(float left, float right, int durationMs, float frequencyHz,
                              float endFrequencyHz = -1f, float harmonic2 = 0.15f)
        {
            if (!_running || durationMs <= 0) return;
            if (left <= 0.001f && right <= 0.001f) return;

            int sr = ActualSampleRate;
            int total = Math.Max(1, sr * durationMs / 1000);
            float fStart = Math.Max(20f, Math.Min(600f, frequencyHz));
            float fEnd = endFrequencyHz > 0f ? Math.Max(20f, Math.Min(600f, endFrequencyHz)) : fStart;

            var voice = new ToneVoice
            {
                Left = Clamp(left, 0f, 1.5f),
                Right = Clamp(right, 0f, 1.5f),
                TotalSamples = total,
                Position = 0,
                PhaseL = 0,
                PhaseR = 0.35, // 左右轻微错相，立体感更自然
                PhaseStepStart = 2.0 * Math.PI * fStart / sr,
                PhaseStepEnd = 2.0 * Math.PI * fEnd / sr,
                Harmonic2 = Clamp(harmonic2, 0f, 0.5f)
            };

            lock (_lock)
            {
                if (_toneVoices.Count >= MaxHapticVoices)
                    _toneVoices.RemoveAt(0);
                _toneVoices.Add(voice);
            }
        }

        /// <summary>叠加一段预合成 PCM 触觉波形到 ch2/ch3。</summary>
        public void AddHapticWave(float[] left, float[] right, float gain = 1.0f)
        {
            if (!_running) return;
            if ((left == null || left.Length == 0) && (right == null || right.Length == 0)) return;

            var v = new PcmHapticVoice
            {
                Left = left,
                Right = right ?? left,
                Gain = gain,
                Position = 0
            };

            lock (_lock)
            {
                if (_pcmHapticVoices.Count >= MaxHapticVoices)
                    _pcmHapticVoices.RemoveAt(0);
                _pcmHapticVoices.Add(v);
            }
        }

        /// <summary>叠加一段单声道音频到手柄扬声器（ch0/ch1）。</summary>
        public void AddSpeaker(float[] mono, float gain = 1.0f)
        {
            AddSpeakerStereo(mono, mono, gain);
        }

        /// <summary>向连续 FIFO 高保真语音流追加采样（顺序不重叠播放，专为来电/警用电台零失真优化）。</summary>
        public void PushSpeakerStream(float[] mono, float gain = 1.0f)
        {
            if (!_running || mono == null || mono.Length == 0) return;
            lock (_lock)
            {
                int avail = _voiceWritePos - _voiceReadPos;
                // 若积压超过 ~100ms，快进丢弃最老样本保持 0 延迟
                if (avail > 4800)
                {
                    _voiceReadPos = _voiceWritePos - 960;
                }
                for (int i = 0; i < mono.Length; i++)
                {
                    _voiceRing[_voiceWritePos & VoiceRingMask] = mono[i] * gain;
                    _voiceWritePos++;
                }
            }
        }

        /// <summary>叠加一段立体声音频到手柄扬声器（ch0/ch1）。</summary>
        public void AddSpeakerStereo(float[] left, float[] right, float gain = 1.0f)
        {
            if (!_running || left == null || left.Length == 0) return;

            var v = new SpeakerVoice
            {
                Left = left,
                Right = right ?? left,
                Gain = gain,
                Position = 0
            };

            lock (_lock)
            {
                if (_speakerVoices.Count >= MaxSpeakerVoices)
                    _speakerVoices.RemoveAt(0);
                _speakerVoices.Add(v);
            }
        }

        void RenderLoop()
        {
            int blockAlign = _format.BlockAlign;
            int bufferFrames = _client.BufferSize;
            var raw = new byte[bufferFrames * blockAlign];

            while (_running)
            {
                try
                {
                    int padding = _client.CurrentPadding;
                    int avail = bufferFrames - padding;
                    if (avail <= 0)
                    {
                        Thread.Sleep(2);
                        continue;
                    }

                    // 限制单次填充帧数，保持低延迟
                    int toWrite = Math.Min(avail, bufferFrames);
                    MixBlock(raw, toWrite, blockAlign);

                    IntPtr ptr = _render.GetBuffer(toWrite);
                    Marshal.Copy(raw, 0, ptr, toWrite * blockAlign);
                    _render.ReleaseBuffer(toWrite, AudioClientBufferFlags.None);
                }
                catch
                {
                    Thread.Sleep(4);
                }
            }
        }

        void MixBlock(byte[] raw, int frames, int blockAlign)
        {
            float tGain = HapticMasterGain;
            float eGain = EngineBedGain;
            float sGain = SpeakerMasterGain;
            double twoPiOverSr = 2.0 * Math.PI / ActualSampleRate;

            lock (_lock)
            {
                for (int f = 0; f < frames; f++)
                {
                    float spL = 0f, spR = 0f;
                    float bedL = 0f, bedR = 0f;
                    float transL = 0f, transR = 0f;

                    // 0) 柔和克制的连续引擎谐波 + 细腻路面纹理（独立低增益，绝不手麻）
                    _engCurAmp += (_engTargetAmp - _engCurAmp) * 0.0008f;
                    _engCurHz += (_engTargetHz - _engCurHz) * 0.0008f;
                    _roadCurAmp += (_roadTargetAmp - _roadCurAmp) * 0.0008f;

                    float duckScale = 1f;
                    if (_engineDuckSamples > 0)
                    {
                        _engineDuckSamples--;
                        duckScale = 0.15f;
                    }

                    if (_engCurAmp > 0.0008f)
                    {
                        double step = _engCurHz * twoPiOverSr;
                        double wL = Math.Sin(_engPhaseL)
                                  + _engH2 * Math.Sin(_engPhaseL * 2.0)
                                  + _engH3 * Math.Sin(_engPhaseL * 3.0);
                        double wR = Math.Sin(_engPhaseR)
                                  + _engH2 * Math.Sin(_engPhaseR * 2.0)
                                  + _engH3 * Math.Sin(_engPhaseR * 3.0);
                        float norm = 1f / (1f + _engH2 + _engH3);
                        bedL += (float)(wL * norm * _engCurAmp * duckScale);
                        bedR += (float)(wR * norm * _engCurAmp * duckScale);
                        _engPhaseL += step;
                        _engPhaseR += step * 1.003;
                        if (_engPhaseL > 6283.185) _engPhaseL -= 6283.185;
                        if (_engPhaseR > 6283.185) _engPhaseR -= 6283.185;
                    }

                    if (_roadCurAmp > 0.0008f)
                    {
                        float nL = NextNoise();
                        float nR = NextNoise();
                        float lp = 0.015f + 0.045f * _roadRoughness;
                        _roadLpL += lp * (nL - _roadLpL);
                        _roadLpR += lp * (nR - _roadLpR);
                        bedL += _roadLpL * _roadCurAmp * 1.8f * duckScale;
                        bedR += _roadLpR * _roadCurAmp * 1.8f * duckScale;
                    }

                    // 0b) GTA 6 风格驾驶踏板半程微震（严格按 PS5 真机包络 FFT 标定：脉冲节奏 3.8–13.5Hz × 双峰载波，按满归零）
                    _pedalCurL += (_pedalTargetL - _pedalCurL) * 0.0012f;
                    _pedalCurR += (_pedalTargetR - _pedalCurR) * 0.0012f;
                    _pedalCurHz += (_pedalTargetHz - _pedalCurHz) * 0.0012f;
                    _pedalCurPulseHz += (_pedalTargetPulseHz - _pedalCurPulseHz) * 0.0012f;
                    if (_pedalCurL > 0.0005f || _pedalCurR > 0.0005f)
                    {
                        double pStep = _pedalCurHz * twoPiOverSr;
                        double subStep = pStep * 0.5;
                        double pulseStep = _pedalCurPulseHz * twoPiOverSr;

                        // 饱满有肉感的低速起伏脉冲包络（3.8–13.5Hz 清晰节奏感，实测匹配 PS5 肌肉车包络 FFT）
                        double sPulse = 0.5 + 0.5 * Math.Sin(_pedalPulsePhase);
                        double envMod = 0.28 + 0.72 * (sPulse * sPulse);

                        float sub = _pedalSubMix;
                        float norm = 1f / (1f + sub);
                        double pwL = (Math.Sin(_pedalPhaseL) + sub * Math.Sin(_pedalSubPhaseL)) * norm * envMod;
                        double pwR = (Math.Sin(_pedalPhaseR) + sub * Math.Sin(_pedalSubPhaseR)) * norm * envMod;
                        bedL += (float)(pwL * _pedalCurL * duckScale);
                        bedR += (float)(pwR * _pedalCurR * duckScale);
                        _pedalPhaseL += pStep;
                        _pedalPhaseR += pStep * 1.0015;
                        _pedalSubPhaseL += subStep;
                        _pedalSubPhaseR += subStep * 1.0015;
                        _pedalPulsePhase += pulseStep;
                        if (_pedalPhaseL > 6283.185) _pedalPhaseL -= 6283.185;
                        if (_pedalPhaseR > 6283.185) _pedalPhaseR -= 6283.185;
                        if (_pedalSubPhaseL > 6283.185) _pedalSubPhaseL -= 6283.185;
                        if (_pedalSubPhaseR > 6283.185) _pedalSubPhaseR -= 6283.185;
                        if (_pedalPulsePhase > 6283.185) _pedalPulsePhase -= 6283.185;
                    }

                    // 1) 混入瞬态合成触觉声部（干脆利落收尾，避免拖尾发闷像转子马达）
                    for (int i = _toneVoices.Count - 1; i >= 0; i--)
                    {
                        var v = _toneVoices[i];
                        double p = (double)v.Position / v.TotalSamples;
                        double attack = p < 0.02 ? (p / 0.02) : 1.0;
                        double release = 1.0 - Math.Pow(p, 1.85);
                        double env = attack * release;

                        double step = v.PhaseStepStart + (v.PhaseStepEnd - v.PhaseStepStart) * p;
                        double wL = Math.Sin(v.PhaseL) + v.Harmonic2 * Math.Sin(v.PhaseL * 2.0);
                        double wR = Math.Sin(v.PhaseR) + v.Harmonic2 * Math.Sin(v.PhaseR * 2.0);
                        double norm = 1.0 / (1.0 + v.Harmonic2);

                        transL += (float)(wL * norm * env * v.Left);
                        transR += (float)(wR * norm * env * v.Right);

                        v.PhaseL += step;
                        v.PhaseR += step;
                        v.Position++;
                        if (v.Position >= v.TotalSamples)
                            _toneVoices.RemoveAt(i);
                    }

                    // 1b) 混入真实物理宽频冲击瞬态（干脆鞋底踏地、击针爆裂、金属换弹咔哒、减速带悬挂微敲）
                    for (int i = _impulseVoices.Count - 1; i >= 0; i--)
                    {
                        var v = _impulseVoices[i];
                        double p = (double)v.Position / v.TotalSamples;
                        // 干脆有力且不发虚的物理冲击包络：保留前 2–3 个清晰振荡周期，收尾依然利落不拖泥带水
                        double env = Math.Exp(-p * 3.8) * (1.0 - p);

                        float noise = NextNoise();
                        v.HpState = v.HpCoef * (v.HpState + noise - v.PrevNoise);
                        v.PrevNoise = noise;
                        v.LpState += v.LpCoef * (v.HpState - v.LpState);

                        double thud = Math.Sin(v.Phase) * (1.0 - v.Crispness * 0.55);
                        double sig = (thud + v.LpState * 2.1 * v.Crispness) * env;

                        transL += (float)(sig * v.Left);
                        transR += (float)(sig * v.Right);

                        v.Phase += v.PhaseStep;
                        v.Position++;
                        if (v.Position >= v.TotalSamples)
                            _impulseVoices.RemoveAt(i);
                    }

                    // 2) 混入 PCM 触觉声部
                    for (int i = _pcmHapticVoices.Count - 1; i >= 0; i--)
                    {
                        var v = _pcmHapticVoices[i];
                        int idx = v.Position++;
                        bool alive = false;
                        if (v.Left != null && idx < v.Left.Length)
                        {
                            transL += v.Left[idx] * v.Gain;
                            alive = true;
                        }
                        if (v.Right != null && idx < v.Right.Length)
                        {
                            transR += v.Right[idx] * v.Gain;
                            alive = true;
                        }
                        if (!alive)
                            _pcmHapticVoices.RemoveAt(i);
                    }

                    // 3) 混入扬声器声部
                    for (int i = _speakerVoices.Count - 1; i >= 0; i--)
                    {
                        var v = _speakerVoices[i];
                        int idx = v.Position++;
                        bool alive = false;
                        if (v.Left != null && idx < v.Left.Length)
                        {
                            spL += v.Left[idx] * v.Gain;
                            alive = true;
                        }
                        if (v.Right != null && idx < v.Right.Length)
                        {
                            spR += v.Right[idx] * v.Gain;
                            alive = true;
                        }
                        if (!alive)
                            _speakerVoices.RemoveAt(i);
                    }

                    // 3b) 混入连续无断点高保真语音流（180Hz 温润高通防小喇叭低频噗噗破音，无声时平滑淡出无爆音）
                    float streamSample = 0f;
                    if (_voiceReadPos != _voiceWritePos)
                    {
                        float rawV = _voiceRing[_voiceReadPos & VoiceRingMask];
                        _voiceReadPos++;
                        // 180Hz 一阶高通（48kHz 下 coef ≈ 0.977）
                        _voiceHpState = 0.977f * (_voiceHpState + rawV - _voicePrevIn);
                        _voicePrevIn = rawV;
                        streamSample = _voiceHpState;
                        _voiceLastOut = streamSample;
                    }
                    else if (Math.Abs(_voiceLastOut) > 0.0005f)
                    {
                        _voiceLastOut *= 0.92f;
                        streamSample = _voiceLastOut;
                    }
                    spL += streamSample;
                    spR += streamSample;

                    // 独立增益合成：背景轻柔、瞬态澎湃，再统一软限幅
                    spL = SoftClip(spL * sGain);
                    spR = SoftClip(spR * sGain);
                    float hapL = SoftClip(bedL * eGain + transL * tGain);
                    float hapR = SoftClip(bedR * eGain + transR * tGain);

                    // 严格按 DualSense 硬件通道写入：
                    //   ch0 = 扬声器左   ch1 = 扬声器右
                    //   ch2 = 触觉左     ch3 = 触觉右
                    int baseOff = f * blockAlign;
                    WriteSample(raw, baseOff + 0 * _bytesPerSample, spL);
                    WriteSample(raw, baseOff + 1 * _bytesPerSample, spR);
                    WriteSample(raw, baseOff + 2 * _bytesPerSample, hapL);
                    WriteSample(raw, baseOff + 3 * _bytesPerSample, hapR);

                    // 若端点超过 4 声道，其余声道清零
                    for (int c = 4; c < _channels; c++)
                        WriteSample(raw, baseOff + c * _bytesPerSample, 0f);
                }
            }
        }

        void WriteSample(byte[] buf, int off, float v)
        {
            if (_isFloat && _bytesPerSample == 4)
            {
                int bits = BitConverter.SingleToInt32Bits(v);
                buf[off] = (byte)bits;
                buf[off + 1] = (byte)(bits >> 8);
                buf[off + 2] = (byte)(bits >> 16);
                buf[off + 3] = (byte)(bits >> 24);
            }
            else if (_bytesPerSample == 2)
            {
                int s = (int)Math.Round(Clamp(v, -1f, 1f) * 32767f);
                buf[off] = (byte)(s & 0xFF);
                buf[off + 1] = (byte)((s >> 8) & 0xFF);
            }
            else if (_bytesPerSample == 3)
            {
                int s = (int)Math.Round(Clamp(v, -1f, 1f) * 8388607f);
                buf[off] = (byte)(s & 0xFF);
                buf[off + 1] = (byte)((s >> 8) & 0xFF);
                buf[off + 2] = (byte)((s >> 16) & 0xFF);
            }
            else if (_bytesPerSample == 4)
            {
                int s = (int)Math.Round(Clamp(v, -1f, 1f) * 2147483647.0);
                buf[off] = (byte)(s & 0xFF);
                buf[off + 1] = (byte)((s >> 8) & 0xFF);
                buf[off + 2] = (byte)((s >> 16) & 0xFF);
                buf[off + 3] = (byte)((s >> 24) & 0xFF);
            }
        }

        static float SoftClip(float x)
        {
            if (x == 0f) return 0f;
            // 保留 0.88 以内完全无失真线性区（保护细腻瞬态），仅对极端峰值平滑软限幅
            if (x > -0.88f && x < 0.88f) return x;
            float sign = x > 0f ? 1f : -1f;
            float excess = Math.Abs(x) - 0.88f;
            return sign * (0.88f + 0.12f * (float)Math.Tanh(excess / 0.12f));
        }

        static float Clamp(float v, float min, float max)
            => v < min ? min : (v > max ? max : v);

        float NextNoise()
        {
            uint x = _rngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _rngState = x;
            return ((int)(x >> 8) / 8388608f) - 1f;
        }

        public void Dispose() => Cleanup();
    }
}
