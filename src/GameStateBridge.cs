using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
namespace DS5WD
{
    /// <summary>从游戏侧同步过来的状态快照。</summary>
    public sealed class GameState
    {
        public string CurrentWeapon = "";
        public int FelonyLevel = 0;
        public float HealthPercent = 100f;
        public bool IsDead = false;
        public bool InCombat = false;
        public bool InVehicle = false;
        public bool InHackingMode = false;
        public bool IsAiming = false;
        public bool InFocusMode = false;
        public bool IsScanning = false;
        public float ScanProgress = 0f;
        public bool IsEvading = false;
        public bool IsLoading = false;
        public bool WheelOpen = false;
        public bool MonitorReady = false;
        public int Battery = 5;
        public int DamageSeq = 0;

        // 载具与三维坐标（用于计算碰撞 G 力与落地颠簸）
        public float VehicleHealth = 100f;
        public string VehicleName = "";
        public float Speed = 0f;
        public int Seat = 0;
        public bool Driveable = true;
        public float PosX = 0f, PosY = 0f, PosZ = 0f;
        public bool HasPos = false;

        // 武器轮盘（替代"当前武器"）
        public string WheelPos = "";
        public int WheelCount = 0;
        public int Reputation = 0;

        /// <summary>黑客模式下准星指着的设施名（用于分类触觉）。</summary>
        public string HackTarget = "";

        /// <summary>武器弹药表：武器 ID -> 弹药数。用于差分识别当前武器。</summary>
        public Dictionary<string, int> AmmoTable = new Dictionary<string, int>();

        /// <summary>本帧新到的事件（一次性消费）。</summary>
        public List<string> Events = new List<string>();

        public long TimestampMs = 0;

        /// <summary>
        /// 判断状态是否过期。统一使用 UTC 毫秒时间戳比较，修复原先与 Stopwatch 混用导致永远不过期的 Bug。
        /// </summary>
        public bool IsStale(long _unusedNowMs = 0, int timeoutMs = 3000)
        {
            if (TimestampMs <= 0) return true;
            long utcNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return (utcNow - TimestampMs) > timeoutMs;
        }
    }

    /// <summary>
    /// 读取游戏侧 Lua 写出的状态文件。
    /// 格式：极简 key=value，每行一个。
    /// </summary>
    public sealed class GameStateBridge
    {
        readonly string _path;
        readonly string _ammoPath;
        DateTime _lastWrite = DateTime.MinValue;
        DateTime _lastAmmoWrite = DateTime.MinValue;
        GameState _current = new GameState();
        bool _loadedOnce;

        public GameStateBridge(string path)
        {
            _path = path;
            // 弹药文件与状态文件同目录
            var dir = Path.GetDirectoryName(path) ?? ".";
            _ammoPath = Path.Combine(dir, "ds5_ammo.txt");
        }

        public GameState Current => _current;

        public GameState Poll()
        {
            try
            {
                if (!File.Exists(_path)) return _current;

                var writeTime = File.GetLastWriteTimeUtc(_path);
                if (_loadedOnce && writeTime == _lastWrite) return _current;

                string text;
                using (var fs = new FileStream(_path, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs))
                {
                    text = sr.ReadToEnd();
                }

                if (string.IsNullOrWhiteSpace(text)) return _current;
                _lastWrite = writeTime;
                _loadedOnce = true;

                var s = Parse(text);
                s.TimestampMs = new DateTimeOffset(writeTime).ToUnixTimeMilliseconds();

                // 弹药表（用于武器差分识别）
                s.AmmoTable = ReadAmmoTable();

                _current = s;
            }
            catch (IOException) { }
            catch (Exception) { }
            return _current;
        }

        static GameState Parse(string text)
        {
            var s = new GameState();
            foreach (var rawLine in text.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#') continue;

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;

                var key = line.Substring(0, eq).Trim();
                var val = line.Substring(eq + 1).Trim();

                switch (key)
                {
                    case "weapon": s.CurrentWeapon = val; break;
                    case "felony":
                        int f = ParseInt(val);
                        // 双保险：Watch Dogs 1 中 FelonyGetType=8 表示无通缉，绝不误判为通缉
                        s.FelonyLevel = (f >= 1 && f <= 5) ? f : 0;
                        break;
                    case "health": s.HealthPercent = ParseFloat(val); break;
                    case "dead": s.IsDead = IsTrue(val); break;
                    case "combat": s.InCombat = IsTrue(val); break;
                    case "loading": s.IsLoading = IsTrue(val); break;
                    case "wheelopen": s.WheelOpen = IsTrue(val); break;
                    case "battery": s.Battery = ParseInt(val); break;
                    case "vehicle": s.InVehicle = IsTrue(val); break;
                    case "hacking": s.InHackingMode = IsTrue(val); break;
                    case "aiming": s.IsAiming = IsTrue(val); break;
                    case "focus": s.InFocusMode = IsTrue(val); break;
                    case "scanning": s.IsScanning = IsTrue(val); break;
                    case "scanpct": s.ScanProgress = ParseFloat(val); break;
                    case "evading": s.IsEvading = IsTrue(val); break;
                    case "monitor": s.MonitorReady = IsTrue(val); break;
                    case "dmgseq": s.DamageSeq = ParseInt(val); break;
                    case "vhealth": s.VehicleHealth = ParseFloat(val); break;
                    case "vname": s.VehicleName = val; break;
                    case "speed": s.Speed = ParseFloat(val); break;
                    case "seat": s.Seat = ParseInt(val); break;
                    case "pos":
                        var coords = val.Split(',');
                        if (coords.Length == 3)
                        {
                            s.PosX = ParseFloat(coords[0]);
                            s.PosY = ParseFloat(coords[1]);
                            s.PosZ = ParseFloat(coords[2]);
                            s.HasPos = true;
                        }
                        break;
                    case "driveable": s.Driveable = IsTrue(val); break;
                    case "wheelpos": s.WheelPos = val; break;
                    case "wheelcount": s.WheelCount = ParseInt(val); break;
                    case "reputation": s.Reputation = ParseInt(val); break;
                    case "hacktarget": s.HackTarget = val; break;
                    case "events":
                        foreach (var e in val.Split(','))
                        {
                            var t = e.Trim();
                            if (t.Length > 0) s.Events.Add(t);
                        }
                        break;
                }
            }
            // 纯原版未运行 Windy City Scripts_Loader 时 monitor=0，避免初始 loading=1 永久锁死所有触觉与扳机
            if (!s.MonitorReady && s.HasPos) s.IsLoading = false;
            return s;
        }

        /// <summary>读取弹药表：格式 id:count,id:count,...</summary>
        Dictionary<string, int> ReadAmmoTable()
        {
            var table = new Dictionary<string, int>();
            try
            {
                if (!File.Exists(_ammoPath)) return table;

                var wt = File.GetLastWriteTimeUtc(_ammoPath);
                if (wt == _lastAmmoWrite && _current.AmmoTable?.Count > 0)
                    return _current.AmmoTable;

                string text;
                using (var fs = new FileStream(_ammoPath, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs))
                    text = sr.ReadToEnd();

                foreach (var part in text.Split(','))
                {
                    var p = part.Trim();
                    if (p.Length == 0) continue;
                    int colon = p.IndexOf(':');
                    if (colon <= 0) continue;

                    var id = p.Substring(0, colon).Trim();
                    var cntStr = p.Substring(colon + 1).Trim();
                    if (int.TryParse(cntStr, NumberStyles.Integer | NumberStyles.AllowDecimalPoint,
                                     CultureInfo.InvariantCulture, out int cnt) && cnt >= 0)
                        table[id] = cnt;
                }
                // Retry an empty read when Lua is rewriting the file.
                if (table.Count > 0) _lastAmmoWrite = wt;
            }
            catch (IOException) { }
            catch (Exception) { }
            return table;
        }

        // Lua 的 tostring 会把整数写成 1.0 / 1.000000 这类形式。
        // 早先只认 "1" 和 "true"，结果 vehicle / hacking / aiming 全部读成 false，
        // 表现为在车里按 L2 走的是武器聊准分支，扳机手感完全错。
        static bool IsTrue(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            if (v == "1") return true;
            if (v.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
                return f != 0f;
            return false;
        }

        static int ParseInt(string v)
        {
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r)) return r;
            if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return (int)f;
            return 0;
        }

        static float ParseFloat(string v)
            => float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0f;
    }
}
