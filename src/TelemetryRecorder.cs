using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace DS5WD
{
    /// <summary>
    /// 零卡顿异步黑匣子遥测记录仪（用于一次性采集真实驾驶/减速带/撞车/地图数据并做离线标定与回归测试）。
    /// 所有 I/O 在低优先级后台线程每 400ms 批量落盘，对主循环与 WASAPI 音频线程零阻塞。
    /// </summary>
    public static class TelemetryRecorder
    {
        static readonly string LogDir = @"D:\HanaAgent\ds5-watchdogs\telemetry";
        static readonly string DriveCsvPath = Path.Combine(LogDir, "drive_telemetry.csv");

        static readonly ConcurrentQueue<string> _queue = new ConcurrentQueue<string>();
        static Thread _writerThread;
        static volatile bool _enabled;
        static long _lastAudioRowMs;
        static int _totalRows;
        const int MaxRows = 25000;

        public static bool Enabled => _enabled;

        public static void Start()
        {
            if (_enabled) return;
            try
            {
                Directory.CreateDirectory(LogDir);
                File.WriteAllText(
                    DriveCsvPath,
                    "tickMs,kind,speed,posX,posY,posZ,posDtMs,dz,vz,dvz,grade,vhealth,r2,l2,steer,bassE,bassSpike,crunchSpike,trans,event\n",
                    Encoding.UTF8);
                _totalRows = 0;
                _enabled = true;
                _writerThread = new Thread(WriterLoop)
                {
                    IsBackground = true,
                    Priority = ThreadPriority.BelowNormal,
                    Name = "ds5-telemetry-writer"
                };
                _writerThread.Start();
            }
            catch
            {
                _enabled = false;
            }
        }

        public static void Stop()
        {
            _enabled = false;
            try { _writerThread?.Join(600); } catch { }
            FlushOnce();
        }

        public static void RecordDrivePos(
            float speed, float posX, float posY, float posZ,
            long posDtMs, float dz, float vz, float dvz, float grade,
            float vhealth, byte r2, byte l2, float steer,
            float bassE, float bassSpike, float trans, string evt)
        {
            if (!_enabled || _totalRows >= MaxRows) return;
            long tick = Environment.TickCount64;
            Interlocked.Increment(ref _totalRows);
            _queue.Enqueue(string.Format(
                CultureInfo.InvariantCulture,
                "{0},POS,{1:F2},{2:F3},{3:F3},{4:F3},{5},{6:F4},{7:F3},{8:F3},{9:F4},{10:F1},{11},{12},{13:F2},{14:F3},{15:F2},0.00,{16:F3},{17}",
                tick, speed, posX, posY, posZ, posDtMs, dz, vz, dvz, grade,
                vhealth, r2, l2, steer, bassE, bassSpike, trans, evt ?? "NONE"));
        }

        public static void RecordAudioSpike(
            float speed, float bassSpike, float crunchSpike, float trans, string evt)
        {
            if (!_enabled || _totalRows >= MaxRows) return;
            long tick = Environment.TickCount64;
            long prev = Interlocked.Read(ref _lastAudioRowMs);
            if (evt == "AUDIO_SPIKE" && tick - prev < 60) return;
            Interlocked.Exchange(ref _lastAudioRowMs, tick);
            Interlocked.Increment(ref _totalRows);
            _queue.Enqueue(string.Format(
                CultureInfo.InvariantCulture,
                "{0},AUD,{1:F2},0,0,0,0,0,0,0,0,0,0,0,0,0,{2:F2},{3:F2},{4:F3},{5}",
                tick, speed, bassSpike, crunchSpike, trans, evt ?? "AUDIO_SPIKE"));
        }

        public static void RecordMarker(string kind, string detail, float speed = 0f)
        {
            if (!_enabled || _totalRows >= MaxRows) return;
            long tick = Environment.TickCount64;
            Interlocked.Increment(ref _totalRows);
            _queue.Enqueue(string.Format(
                CultureInfo.InvariantCulture,
                "{0},{1},{2:F2},0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,{3}",
                tick, kind ?? "MARK", speed, detail ?? ""));
        }

        static void WriterLoop()
        {
            while (_enabled)
            {
                Thread.Sleep(400);
                FlushOnce();
            }
            FlushOnce();
        }

        static void FlushOnce()
        {
            if (_queue.IsEmpty) return;
            try
            {
                var sb = new StringBuilder(4096);
                while (_queue.TryDequeue(out var line))
                {
                    sb.AppendLine(line);
                }
                if (sb.Length > 0)
                {
                    File.AppendAllText(DriveCsvPath, sb.ToString(), Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}
