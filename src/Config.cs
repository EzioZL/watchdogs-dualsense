using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace DS5WD
{
    /// <summary>
    /// 配置文件读取。ini 格式，容错优先：读不到就用默认值，绝不因为配置错误而崩。
    /// </summary>
    public sealed class Config
    {
        readonly Dictionary<string, Dictionary<string, string>> _sections =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        public string Path { get; private set; } = "";

        /// <summary>加载结果：文件不存在时为 false（仍会用默认值）。</summary>
        public bool Loaded { get; private set; }

        public static Config Load(string path)
        {
            var c = new Config { Path = path };
            try
            {
                if (!File.Exists(path)) return c;

                string cur = "General";
                foreach (var raw in File.ReadAllLines(path))
                {
                    var line = raw.Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("--")) continue;

                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        cur = line.Substring(1, line.Length - 2).Trim();
                        if (!c._sections.ContainsKey(cur))
                            c._sections[cur] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        continue;
                    }

                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;

                    var k = line.Substring(0, eq).Trim();
                    var v = line.Substring(eq + 1).Trim();

                    if (!c._sections.ContainsKey(cur))
                        c._sections[cur] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    c._sections[cur][k] = v;
                }
                c.Loaded = true;
            }
            catch { }
            return c;
        }

        public string GetString(string section, string key, string fallback)
        {
            if (_sections.TryGetValue(section, out var s) && s.TryGetValue(key, out var v))
                return v;
            return fallback;
        }

        public int GetInt(string section, string key, int fallback)
        {
            var v = GetString(section, key, null);
            if (v == null) return fallback;
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) ? r : fallback;
        }

        public float GetFloat(string section, string key, float fallback)
        {
            var v = GetString(section, key, null);
            if (v == null) return fallback;
            return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float r) ? r : fallback;
        }

        public bool GetBool(string section, string key, bool fallback)
        {
            var v = GetString(section, key, null);
            if (v == null) return fallback;
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>写入一个值（内存中，不落盘）。</summary>
        public void Set(string section, string key, string value)
        {
            if (!_sections.ContainsKey(section))
                _sections[section] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _sections[section][key] = value;
        }

        public void SetInt(string section, string key, int value)
            => Set(section, key, value.ToString(CultureInfo.InvariantCulture));

        public void SetFloat(string section, string key, float value)
            => Set(section, key, value.ToString("0.###", CultureInfo.InvariantCulture));

        public void SetBool(string section, string key, bool value)
            => Set(section, key, value ? "1" : "0");

        /// <summary>把键名（如 "Tab"、"E"、"F1"）转成虚拟键码。认不出来就用 fallback。</summary>
        public static ushort ParseKey(string name, ushort fallback)
        {
            if (string.IsNullOrWhiteSpace(name)) return fallback;
            var n = name.Trim();

            // 单字母
            if (n.Length == 1)
            {
                char ch = char.ToUpperInvariant(n[0]);
                if (ch >= 'A' && ch <= 'Z') return (ushort)ch;
                if (ch >= '0' && ch <= '9') return (ushort)ch;
            }

            // 常见命名
            switch (n.ToUpperInvariant())
            {
                case "TAB": return VK.Tab;
                case "SPACE": return VK.Space;
                case "ENTER":
                case "RETURN": return VK.Return;
                case "ESC":
                case "ESCAPE": return VK.Escape;
                case "UP": return VK.Up;
                case "DOWN": return VK.Down;
                case "LEFT": return VK.Left;
                case "RIGHT": return VK.Right;
                case "F1": return VK.F1;
            }

            // F2-F12
            if (n.Length >= 2 && (n[0] == 'F' || n[0] == 'f'))
            {
                if (int.TryParse(n.Substring(1), out int fn) && fn >= 1 && fn <= 12)
                    return (ushort)(0x6F + fn); // F1=0x70
            }

            return fallback;
        }
    }
}
