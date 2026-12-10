using System;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace DS5WD
{
    /// <summary>
    /// 系统音频回环捕获。
    ///
    /// 这是"完全不需要 mod"路线的核心：
    ///   不读游戏内存、不装 Lua 插件，
    ///   直接监听游戏正在播的声音，
    ///   从音频里提取低频能量，变成触觉。
    ///
    /// 依据：索尼自己就是用神经网络从游戏音效自动生成触觉的。
    /// 音频本身携带了"撞击有多重、地面多粗糙"的信息。
    /// </summary>
    public sealed class AudioLoopback : IDisposable
    {
        WasapiLoopbackCapture _capture;
        MMDevice _device;

        // 分析结果（音频线程写，主线程读）
        volatile float _bassEnergy;
        volatile float _leftEnergy;
        volatile float _rightEnergy;

        // 滤波器状态
        float _lpState;
        float _dcState;
        float _bassSmooth;
        float _bassBackground = 0.015f; // 过去 ~1.5 秒的低频背景均值（用于无视系统音量大小检测相对爆炸突增）
        float _bassSpikeRatio;          // 当前低频相对背景的突增倍数（爆炸通常 > 3.2x）
        float _crunchHpState;
        float _crunchPrevIn;
        float _crunchLpState;
        float _crunchBg = 0.012f;
        float _crunchSpikeRatio;        // 130–480Hz 金属撞击/减速带悬挂闷响相对突增倍率
        float _crunchHpCoef, _crunchLpCoef;
        int _silentFrames;
        bool _wasSilent;
        long _warmupMuteUntilMs;
        long _fastTrackUntilMs;
        float _prevLp;
        float _prevBass;
        float _transientEnv;

        /// <summary>切窗口、退出暂停或刚上车时立刻重置自适应底噪并开启热身静默窗，彻底杜绝恢复游戏后前 5 秒假撞车乱震。</summary>
        public void ResetAdaptiveBaseline(int muteMs = 1600)
        {
            long now = Environment.TickCount64;
            _warmupMuteUntilMs = Math.Max(_warmupMuteUntilMs, now + muteMs);
            _fastTrackUntilMs  = Math.Max(_fastTrackUntilMs,  now + Math.Max(1000, muteMs));
            _bassSpikeRatio = 1f;
            _crunchSpikeRatio = 1f;
            _transientEnv = 0f;
        }

        /// <summary>
        /// 10ms 级实时物理撞击回调（在 WASAPI 音频回调线程直接触发，零主循环延迟）：
        /// 参数：(bassSpike, crunchSpike, transient, leftEnergy, rightEnergy)。
        /// 专用于零延迟撞车、高处跳落着地与减速带悬挂闷响！
        /// </summary>
        public Action<float, float, float, float, float> OnFastImpact;

        // 警用电台智能中置人声提取器（720–2700Hz Mid/Side 分离 + 排斥直升机低中频桨叶噪声）
        float _voiceHpState;
        float _voicePrevIn;
        float _voiceLpState;
        float _sideHpState;
        float _sidePrevIn;
        float _sideLpState;
        float _voiceHpCoef;
        float _voiceLpCoef;
        float _voiceSmooth;
        float _voiceAgcGain = 3.2f;
        float _voiceGateEnv = 0f;
        int _autoPhoneHoldFrames = 0;
        public volatile bool VoicePassthroughEnabled = false;
        /// <summary>通缉状态或主动窃听窗口下的警用/通话增强模式。</summary>
        public volatile bool PoliceRadioBoost = false;
        /// <summary>全天候自动来电纯中置电话语音检测（严格排斥立体声车载音乐与 3D 路人，只抓 2D 单声道电话人声）。</summary>
        public volatile bool AutoPhoneVoiceDetect = false;
        public float VoicePassthroughGain = 0.88f;
        public Action<float[], float> OnVoiceAudio;

        /// <summary>当前中频人声占比（0–1）。</summary>
        public float VoiceBandEnergy => _voiceSmooth;

        /// <summary>当前低频相对过去背景的突增倍数（无视系统音量高低，专抓手雷/警车/蒸汽管爆炸与撞击）。</summary>
        public float BassSpikeRatio => _bassSpikeRatio;

        /// <summary>当前 130–480Hz 中低频金属/甩棍打击声相对过去背景的突增倍数。</summary>
        public float CrunchSpikeRatio => _crunchSpikeRatio;

        public bool IsRunning { get; private set; }
        public string DeviceName { get; private set; } = "";
        public string LastError { get; private set; } = "";

        /// <summary>低频下限（Hz）。</summary>
        public float BassLowHz = 25f;

        /// <summary>低频上限（Hz）。触觉只关心这个以下。</summary>
        public float BassHighHz = 140f;

        /// <summary>瞬态检测灵敏度。</summary>
        public float TransientThreshold = 0.12f;

        /// <summary>低频能量放大系数。</summary>
        public float BassGain = 3.0f;

        float _lpCoef, _hpCoef;

        public float BassEnergy => _bassSmooth;
        public float TransientStrength => _transientEnv;
        public float LeftEnergy => _leftEnergy;
        public float RightEnergy => _rightEnergy;
        public int SampleRate { get; private set; } = 48000;

        public bool Open()
        {
            try
            {
                var en = new MMDeviceEnumerator();
                _device = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                if (_device == null) { LastError = "没有默认音频输出设备"; return false; }

                DeviceName = _device.FriendlyName;
                try
                {
                    var v = _device.AudioEndpointVolume;
                    if (v != null)
                        Console.WriteLine($"主放音状态：{DeviceName}  音量={(v.MasterVolumeLevelScalar * 100f):F0}%  静音={v.Mute}");
                }
                catch { }
                _capture = new WasapiLoopbackCapture(_device);
                SampleRate = _capture.WaveFormat.SampleRate;
                UpdateCoefficients();

                _capture.DataAvailable += OnData;
                _capture.RecordingStopped += (s, e) =>
                {
                    if (e.Exception != null) LastError = e.Exception.Message;
                };

                _capture.StartRecording();
                IsRunning = true;
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        void UpdateCoefficients()
        {
            double dt = 1.0 / SampleRate;

            double rc = 1.0 / (2 * Math.PI * BassHighHz);
            _lpCoef = (float)(dt / (rc + dt));

            double rcH = 1.0 / (2 * Math.PI * BassLowHz);
            _hpCoef = (float)(rcH / (rcH + dt));

            // 警用对讲机窄带滤波：高通 720Hz（彻底切掉直升机桨叶基频与引擎）+ 低通 2700Hz（聚焦清晰警员电台语音）
            double rcVoiceHp = 1.0 / (2 * Math.PI * 720.0);
            _voiceHpCoef = (float)(rcVoiceHp / (rcVoiceHp + dt));
            double rcVoiceLp = 1.0 / (2 * Math.PI * 2700.0);
            _voiceLpCoef = (float)(dt / (rcVoiceLp + dt));

            // 撞击/减速带悬挂中低频带通（130–480Hz），专抓金属碰撞声与轮胎过坎闷响
            double rcCrHp = 1.0 / (2 * Math.PI * 130.0);
            _crunchHpCoef = (float)(rcCrHp / (rcCrHp + dt));
            double rcCrLp = 1.0 / (2 * Math.PI * 480.0);
            _crunchLpCoef = (float)(dt / (rcCrLp + dt));
        }

        void OnData(object sender, WaveInEventArgs e)
        {
            try
            {
                var fmt = _capture.WaveFormat;
                int channels = fmt.Channels;
                int bytesPerSample = fmt.BitsPerSample / 8;
                int frameSize = channels * bytesPerSample;
                int frames = e.BytesRecorded / frameSize;
                if (frames <= 0) return;

                float peakL = 0, peakR = 0, bassSum = 0, crunchSum = 0;
                bool passVoice = (VoicePassthroughEnabled || AutoPhoneVoiceDetect) && OnVoiceAudio != null;
                float[] voiceBuf = passVoice ? new float[frames] : null;
                float voicePeak = 0f;
                double midVoiceSq = 0.0;
                double sideVoiceSq = 0.0;
                double lowMidSq = 0.0;

                for (int i = 0; i < frames; i++)
                {
                    int off = i * frameSize;
                    float l = ReadSample(e.Buffer, off, fmt);
                    float r = channels > 1 ? ReadSample(e.Buffer, off + bytesPerSample, fmt) : l;

                    float mono = (l + r) * 0.5f;
                    float sideRaw = (l - r) * 0.5f;

                    // 提取居中声道（Mid）720–2700Hz 警员电台语音
                    _voiceHpState = _voiceHpCoef * (_voiceHpState + mono - _voicePrevIn);
                    _voicePrevIn = mono;
                    _voiceLpState += _voiceLpCoef * (_voiceHpState - _voiceLpState);
                    float mv = _voiceLpState;
                    float av = Math.Abs(mv);
                    if (av > voicePeak) voicePeak = av;
                    midVoiceSq += mv * mv;
                    if (passVoice)
                        voiceBuf[i] = mv;

                    // 提取立体声差（Side）同频段能量：3D 直升机/警笛/过车 Side 很大，2D 警员电台几乎为 0！
                    _sideHpState = _voiceHpCoef * (_sideHpState + sideRaw - _sidePrevIn);
                    _sidePrevIn = sideRaw;
                    _sideLpState += _voiceLpCoef * (_sideHpState - _sideLpState);
                    sideVoiceSq += _sideLpState * _sideLpState;

                    // 提取 130–480Hz 碰撞金属碎裂 / 过减速带悬挂 / 直升机桨叶噪声频段
                    _crunchHpState = _crunchHpCoef * (_crunchHpState + mono - _crunchPrevIn);
                    _crunchPrevIn = mono;
                    _crunchLpState += _crunchLpCoef * (_crunchHpState - _crunchLpState);
                    float ac = Math.Abs(_crunchLpState);
                    if (ac > crunchSum) crunchSum = ac;
                    lowMidSq += _crunchLpState * _crunchLpState;

                    // 一阶低通：保留低频
                    _lpState += _lpCoef * (mono - _lpState);

                    // 一阶高通：减去慢变化的直流分量
                    _dcState = _hpCoef * (_dcState + _lpState - _prevLp);
                    _prevLp = _lpState;

                    float bass = _lpState - _dcState;
                    float absBass = Math.Abs(bass);
                    if (absBass > bassSum) bassSum = absBass;

                    float absL = Math.Abs(l), absR = Math.Abs(r);
                    if (absL > peakL) peakL = absL;
                    if (absR > peakR) peakR = absR;
                }

                // ── 无视 Windows 音量大小的相对突增倍率（带静音恢复快追与防误触热身窗！）──
                float rawBass = bassSum;
                long tickNow = Environment.TickCount64;
                if (rawBass < 0.006f && crunchSum < 0.006f)
                {
                    if (_silentFrames < 100) _silentFrames++;
                    if (_silentFrames >= 25) _wasSilent = true;
                }
                else
                {
                    if (_wasSilent)
                    {
                        // 刚刚从暂停/切窗口静音恢复：1.6 秒热身静默 + 0.15 秒瞬时追平背景音量，绝不把恢复引擎声当连环撞车！
                        _wasSilent = false;
                        _warmupMuteUntilMs = Math.Max(_warmupMuteUntilMs, tickNow + 1600);
                        _fastTrackUntilMs  = Math.Max(_fastTrackUntilMs,  tickNow + 1200);
                    }
                    _silentFrames = 0;
                }

                bool inWarmup = tickNow < _warmupMuteUntilMs;
                bool fastTrack = tickNow < _fastTrackUntilMs;

                float bgFloor = Math.Max(0.004f, _bassBackground);
                float trackRate = fastTrack ? 0.25f : (rawBass > _bassBackground * 2.0f ? 0.006f : 0.030f);
                _bassBackground = _bassBackground * (1f - trackRate) + rawBass * trackRate;

                float crunchFloor = Math.Max(0.004f, _crunchBg);
                float crRate = fastTrack ? 0.25f : (crunchSum > _crunchBg * 2.0f ? 0.007f : 0.032f);
                _crunchBg = _crunchBg * (1f - crRate) + crunchSum * crRate;

                if (inWarmup)
                {
                    _bassSpikeRatio = 1f;
                    _crunchSpikeRatio = 1f;
                    _transientEnv = 0f;
                }
                else
                {
                    _bassSpikeRatio = rawBass / bgFloor;
                    _crunchSpikeRatio = crunchSum / crunchFloor;
                }

                float bassNow = Math.Min(1f, bassSum * BassGain);

                if (bassNow > _bassSmooth) _bassSmooth = bassNow;
                else _bassSmooth *= 0.82f;
                _bassEnergy = _bassSmooth;

                float rise = bassNow - _prevBass;
                if (rise > TransientThreshold || _bassSpikeRatio > 2.4f)
                {
                    float fromRatio = Math.Min(1f, Math.Max(0f, (_bassSpikeRatio - 1.9f) * 0.30f));
                    _transientEnv = Math.Max(Math.Min(1f, rise * 2.4f), fromRatio);
                }
                else
                {
                    _transientEnv *= 0.78f;
                }

                _prevBass = bassNow;

                _leftEnergy = Math.Min(1f, peakL * 1.6f);
                _rightEnergy = Math.Min(1f, peakR * 1.6f);
                _voiceSmooth = _voiceSmooth * 0.7f + Math.Min(1f, voicePeak * 2.5f) * 0.3f;

                // 10ms 级零延迟物理冲击回调（只在非热身期且出现明显相对突增时派发，几乎零开销）
                if (!inWarmup && (_bassSpikeRatio >= 2.15f || _crunchSpikeRatio >= 2.35f || _transientEnv >= 0.25f) && OnFastImpact != null)
                {
                    OnFastImpact(_bassSpikeRatio, _crunchSpikeRatio, _transientEnv, _leftEnergy, _rightEnergy);
                }

                // ── 智能 Mid/Side 中置警员/电话语音提取（排斥 3D 直升机/警笛/车载立体声音乐，只放行纯居中人声）──
                float midVoiceRms = (float)Math.Sqrt(midVoiceSq / frames);
                float sideVoiceRms = (float)Math.Sqrt(sideVoiceSq / frames);
                float lowMidRms = (float)Math.Sqrt(lowMidSq / frames);

                // 模式 A（通缉电台 / 主动窃听窗口）：四重门禁放行居中人声，排斥 3D 直升机与爆炸
                bool pureCenterDispatch = PoliceRadioBoost
                    && midVoiceRms > 0.006f
                    && sideVoiceRms < midVoiceRms * 0.28f
                    && midVoiceRms > lowMidRms * 0.62f
                    && bassNow < 0.36f
                    && _bassSpikeRatio < 1.95f;

                // 模式 B（全天候自动剧情/NPC 来电检测）：
                //   来电人声经过电话窄带滤波且 100% 2D 纯单声道居中（Side 极低 < 14% Mid），
                //   720–2700Hz 语音频段明显压过 130–480Hz 胸腔/引擎低中频，且无低音鼓点；
                //   需连续 ~60ms 稳定命中才开闸，彻底杜绝音乐与路人误闯！
                bool rawAutoPhone = AutoPhoneVoiceDetect
                    && midVoiceRms > 0.011f
                    && sideVoiceRms < midVoiceRms * 0.14f
                    && midVoiceRms > lowMidRms * 1.05f
                    && bassNow < 0.20f
                    && _bassSpikeRatio < 1.65f;

                if (rawAutoPhone) _autoPhoneHoldFrames = Math.Min(18, _autoPhoneHoldFrames + 1);
                else _autoPhoneHoldFrames = Math.Max(0, _autoPhoneHoldFrames - 2);
                bool autoPhoneActive = _autoPhoneHoldFrames >= 5;

                float targetGate = (pureCenterDispatch || autoPhoneActive) ? 1.0f : 0.0f;
                // 平滑启停包络（20ms 快速开闸不错过字头，65ms 柔和收尾不噼啪爆音）
                float gateCoef = targetGate > _voiceGateEnv ? 0.45f : 0.16f;
                _voiceGateEnv += (targetGate - _voiceGateEnv) * gateCoef;

                if (passVoice && _voiceGateEnv > 0.04f)
                {
                    float targetLevel = 0.78f;
                    float desiredGain = Math.Min(12f, targetLevel / Math.Max(0.008f, voicePeak));
                    _voiceAgcGain = _voiceAgcGain * 0.82f + desiredGain * 0.18f;
                    float envScale = _voiceGateEnv;
                    for (int i = 0; i < frames; i++)
                        voiceBuf[i] = (float)Math.Tanh(voiceBuf[i] * _voiceAgcGain) * envScale;
                    OnVoiceAudio?.Invoke(voiceBuf, VoicePassthroughGain);
                }
            }
            catch { }
        }

        static float ReadSample(byte[] buf, int off, WaveFormat fmt)
        {
            if (fmt.Encoding == WaveFormatEncoding.IeeeFloat || fmt.BitsPerSample == 32)
                return BitConverter.ToSingle(buf, off);
            if (fmt.BitsPerSample == 16)
                return BitConverter.ToInt16(buf, off) / 32768f;
            if (fmt.BitsPerSample == 24)
            {
                int v = buf[off] | (buf[off + 1] << 8) | (buf[off + 2] << 16);
                if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
                return v / 8388608f;
            }
            return 0f;
        }

        public void Dispose()
        {
            try
            {
                IsRunning = false;
                _capture?.StopRecording();
                _capture?.Dispose();
            }
            catch { }
            _capture = null;
        }
    }
}
