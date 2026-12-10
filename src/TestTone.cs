using System;
using System.Threading;
using NAudio.Wave;

namespace DS5WD
{
    /// <summary>测试用：往默认输出设备播一段已知低频，用来验证回环链路。</summary>
    public sealed class TestTone
    {
        WasapiOut _out;
        ToneProvider _prov;

        public void Start(float freqHz = 55f, float amp = 0.35f)
        {
            _prov = new ToneProvider(freqHz, amp);
            var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            var dev = en.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render,
                                                 NAudio.CoreAudioApi.Role.Multimedia);
            _out = new WasapiOut(dev, NAudio.CoreAudioApi.AudioClientShareMode.Shared, false, 100);
            _out.Init(_prov);
            _out.Play();
        }

        public void Stop()
        {
            try { _out?.Stop(); _out?.Dispose(); } catch { }
            _out = null;
        }

        class ToneProvider : IWaveProvider
        {
            readonly float _freq, _amp;
            double _phase;
            int _remaining;
            public WaveFormat WaveFormat { get; } = new WaveFormatExtensible(48000, 32, 2);

            public ToneProvider(float freq, float amp)
            {
                _freq = freq; _amp = amp;
                _remaining = 48000 * 3; // 3 秒
            }

            public int Read(byte[] buffer, int offset, int count)
            {
                int frames = count / 8;
                for (int i = 0; i < frames; i++)
                {
                    float v = 0;
                    if (_remaining > 0)
                    {
                        v = (float)(Math.Sin(_phase) * _amp);
                        _phase += 2 * Math.PI * _freq / 48000;
                        // 低频脉冲式包络，模拟撞击
                        double t = (double)(48000 * 3 - _remaining) / 48000;
                        double env = 0.5 + 0.5 * Math.Cos(2 * Math.PI * 1.5 * t);
                        v *= (float)env;
                        _remaining--;
                    }
                    var b = BitConverter.GetBytes(v);
                    Array.Copy(b, 0, buffer, offset + i * 8, 4);
                    Array.Copy(b, 0, buffer, offset + i * 8 + 4, 4);
                }
                return frames * 8;
            }
        }
    }
}
