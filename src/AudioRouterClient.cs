using System;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;

namespace DS5WD
{
    /// <summary>
    /// 与游戏内 zDS5AudioRouter.asi 共享内存对接的 0 延迟音频路由客户端：
    ///   · 控制游戏在通缉电台 / 窃听通话 / 电话窄带语音时，把 5.1 里的第 3 声道（FC 中置）
    ///     原地从电视主混音抽离并置零（电视 0% 串音、无回声），
    ///   · 同时 5ms 级零延迟读取原始 FC 浮点流直推 DualSense 扬声器（ch0/ch1）。
    /// </summary>
    public sealed class AudioRouterClient : IDisposable
    {
        const string ShmName = "Local\\DS5WatchDogs_AudioRouter";
        const uint ShmMagic = 0x44533541u; // 'DS5A'
        const uint ShmVersion = 1u;
        const int RingSamples = 32768;
        const int RingMask = RingSamples - 1;

        // 必须与 zDS5AudioRouter.c 中的 DS5AudioShm 结构体字节偏移 100% 一致
        const int OffMagic        = 0;
        const int OffVersion      = 4;
        const int OffSampleRate   = 8;
        const int OffChannels     = 12;
        const int OffFormatTag    = 16;
        const int OffBitsPerSample = 20;
        const int OffRouteMode    = 24;
        const int OffPadActive    = 28;
        const int OffFcRms        = 32;
        const int OffFcVoiceRms   = 36;
        const int OffFcLowRms     = 40;
        const int OffWritePos     = 44;
        const int OffReadPos      = 48;
        const int OffRing         = 52;
        const int TotalBytes      = OffRing + RingSamples * 4;

        MemoryMappedFile _mmf;
        MemoryMappedViewAccessor _view;
        Thread _thread;
        volatile bool _running;
        volatile bool _asiConnected;
        uint _localReadPos;
        float _agcGain = 1.6f;

        /// <summary>收到零延迟原始 FC 音频块时回调（直接喂给 DualSense 扬声器连续 FIFO 流）。</summary>
        public Action<float[], float> OnAudioChunk;

        /// <summary>游戏内的 zDS5AudioRouter.asi 是否已上线并挂接到 6 声道音频流。</summary>
        public bool IsAsiConnected => _asiConnected;

        /// <summary>当前是否正在把中置 FC 专属路由到手柄喇叭。</summary>
        public bool IsPadDivertActive => _view != null && _view.ReadUInt32(OffPadActive) != 0;

        public float Gain = 1.0f;

        public bool Start()
        {
            try
            {
                _mmf = MemoryMappedFile.CreateOrOpen(ShmName, TotalBytes, MemoryMappedFileAccess.ReadWrite);
                _view = _mmf.CreateViewAccessor(0, TotalBytes, MemoryMappedFileAccess.ReadWrite);

                if (_view.ReadUInt32(OffMagic) != ShmMagic)
                {
                    _view.Write(OffMagic, ShmMagic);
                    _view.Write(OffVersion, ShmVersion);
                    _view.Write(OffRouteMode, 0u);
                    _view.Write(OffWritePos, 0u);
                    _view.Write(OffReadPos, 0u);
                }

                _localReadPos = _view.ReadUInt32(OffWritePos);
                _running = true;
                _thread = new Thread(PumpLoop) { IsBackground = true, Name = "ds5-audio-router", Priority = ThreadPriority.AboveNormal };
                _thread.Start();
                return true;
            }
            catch
            {
                Dispose();
                return false;
            }
        }

        /// <summary>
        /// 设置音频路由模式：
        ///   0 = 正常全部走电视音箱
        ///   1 = 强制抽离 FC 中置独家走手柄喇叭（通缉警用电台 / 按 □ 窃听通话）
        ///   2 = 自动电话窄带 EQ 识别（来电自动抽离 FC 独家走手柄喇叭，平时走电视）
        /// </summary>
        public void SetRouteMode(uint mode)
        {
            if (_view == null) return;
            try
            {
                _view.Write(OffRouteMode, mode);
                _asiConnected = (_view.ReadUInt32(OffChannels) == 6 && _view.ReadUInt32(OffSampleRate) > 0);
            }
            catch { }
        }

        /// <summary>清空共享内存里的旧积压音频帧，防止刚启动或刚切回游戏时手柄喇叭突然爆出一声旧杂音。</summary>
        public void Flush()
        {
            if (_view == null) return;
            try
            {
                uint wp = _view.ReadUInt32(OffWritePos);
                _localReadPos = wp;
                _view.Write(OffReadPos, wp);
            }
            catch { }
        }

        void PumpLoop()
        {
            var chunk = new float[2048];
            while (_running)
            {
                try
                {
                    if (_view == null) { Thread.Sleep(20); continue; }

                    uint ch = _view.ReadUInt32(OffChannels);
                    uint sr = _view.ReadUInt32(OffSampleRate);
                    _asiConnected = (ch == 6 && sr > 0);

                    uint wp = _view.ReadUInt32(OffWritePos);
                    uint avail = wp - _localReadPos;
                    if (avail == 0)
                    {
                        Thread.Sleep(4);
                        continue;
                    }

                    // 如果积压超过 ~120ms（如切后台），快进到最新位置保证 0 延迟
                    if (avail > 6000)
                    {
                        _localReadPos = wp - 1024;
                        avail = 1024;
                    }

                    int take = (int)Math.Min((uint)chunk.Length, avail);
                    float peak = 0f;
                    for (int i = 0; i < take; i++)
                    {
                        int idx = (int)((_localReadPos + (uint)i) & (uint)RingMask);
                        float s = _view.ReadSingle(OffRing + idx * 4);
                        float a = Math.Abs(s);
                        if (a > peak) peak = a;
                        chunk[i] = s;
                    }
                    _localReadPos += (uint)take;
                    _view.Write(OffReadPos, _localReadPos);

                    if (peak > 0.0005f && OnAudioChunk != null)
                    {
                        // 干净线性动态电平控制（上限 2.4x，不强推 Tanh 失真，还原最清澈的人声细节！）
                        float desired = Math.Min(2.4f, Math.Max(1.0f, 0.52f / Math.Max(0.03f, peak)));
                        _agcGain = _agcGain * 0.94f + desired * 0.06f;

                        var outBuf = new float[take];
                        for (int i = 0; i < take; i++)
                        {
                            float v = chunk[i] * _agcGain;
                            // 仅对极端峰值做温和软限幅（0.82 以内 100% 线性无失真）
                            if (v > 0.82f) v = 0.82f + 0.18f * (float)Math.Tanh((v - 0.82f) / 0.18f);
                            else if (v < -0.82f) v = -0.82f + 0.18f * (float)Math.Tanh((v + 0.82f) / 0.18f);
                            outBuf[i] = v;
                        }

                        OnAudioChunk(outBuf, Gain);
                    }
                }
                catch
                {
                    Thread.Sleep(20);
                }
            }
        }

        public void Dispose()
        {
            _running = false;
            try { SetRouteMode(0); } catch { }
            try { _thread?.Join(200); } catch { }
            try { _view?.Dispose(); } catch { }
            try { _mmf?.Dispose(); } catch { }
            _view = null;
            _mmf = null;
        }
    }
}
