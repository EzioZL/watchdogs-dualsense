using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace DS5WD
{
    /// <summary>
    /// 控制台双向分流日志（将隐藏运行的 DS5Engine.exe 标准输出/错误实时写入 logs\ds5_engine.log）。
    /// </summary>
    public sealed class EngineLogTee : TextWriter
    {
        readonly TextWriter _console;
        readonly StreamWriter _file;
        readonly object _lock = new object();
        readonly long _maxBytes;
        long _writtenBytes;
        bool _lineStart = true;

        public string LogPath { get; }
        public override Encoding Encoding => Encoding.UTF8;

        EngineLogTee(TextWriter console, string logPath, long maxBytes)
        {
            _console = console;
            LogPath = logPath;
            _maxBytes = maxBytes;

            string dir = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            try
            {
                if (File.Exists(logPath))
                {
                    string prev = Path.Combine(dir ?? "", "ds5_engine.prev.log");
                    File.Copy(logPath, prev, overwrite: true);
                }
            }
            catch { }

            var fs = new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            _file = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
        }

        public static EngineLogTee Install(string logDir, long maxBytes = 2 * 1024 * 1024)
        {
            try
            {
                string logPath = Path.Combine(logDir, "ds5_engine.log");
                var tee = new EngineLogTee(Console.Out, logPath, maxBytes);
                Console.SetOut(tee);
                Console.SetError(tee);
                tee.WriteRawLine($"=== DS5Engine Log Started {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} ===");
                return tee;
            }
            catch
            {
                return null;
            }
        }

        void WriteRawLine(string line)
        {
            lock (_lock)
            {
                try
                {
                    _file.WriteLine(line);
                    _writtenBytes += Encoding.UTF8.GetByteCount(line) + 2;
                }
                catch { }
            }
        }

        public override void Write(char value)
        {
            lock (_lock)
            {
                try { _console?.Write(value); } catch { }
                if (_writtenBytes >= _maxBytes) return;
                try
                {
                    if (_lineStart && value != '\r' && value != '\n')
                    {
                        string ts = $"[{DateTime.Now:HH:mm:ss.fff}] ";
                        _file.Write(ts);
                        _writtenBytes += ts.Length;
                        _lineStart = false;
                    }
                    _file.Write(value);
                    _writtenBytes++;
                    if (value == '\n') _lineStart = true;
                }
                catch { }
            }
        }

        public override void Write(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            lock (_lock)
            {
                try { _console?.Write(value); } catch { }
                if (_writtenBytes >= _maxBytes) return;
                try
                {
                    for (int i = 0; i < value.Length; i++)
                    {
                        char c = value[i];
                        if (_lineStart && c != '\r' && c != '\n')
                        {
                            string ts = $"[{DateTime.Now:HH:mm:ss.fff}] ";
                            _file.Write(ts);
                            _writtenBytes += ts.Length;
                            _lineStart = false;
                        }
                        _file.Write(c);
                        _writtenBytes++;
                        if (c == '\n') _lineStart = true;
                    }
                }
                catch { }
            }
        }

        public override void Flush()
        {
            lock (_lock)
            {
                try { _console?.Flush(); } catch { }
                try { _file?.Flush(); } catch { }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_lock)
                {
                    try { _file?.Flush(); _file?.Dispose(); } catch { }
                }
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>控制中心轻量级事件日志（logs\ds5_ui.log）。</summary>
    public static class UiLogger
    {
        static readonly object _lock = new object();
        static string _logPath = "";

        public static string LogPath => _logPath;

        public static void Init(string appDir)
        {
            try
            {
                string logDir = Path.Combine(appDir, "logs");
                Directory.CreateDirectory(logDir);
                _logPath = Path.Combine(logDir, "ds5_ui.log");

                if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 512 * 1024)
                {
                    string prev = Path.Combine(logDir, "ds5_ui.prev.log");
                    File.Copy(_logPath, prev, overwrite: true);
                    File.WriteAllText(_logPath, "", new UTF8Encoding(false));
                }
                Log("INFO", "=== WatchDogs_DS5 Hub Started ===");
            }
            catch { }
        }

        public static void Log(string level, string message)
        {
            if (string.IsNullOrEmpty(_logPath)) return;
            lock (_lock)
            {
                try
                {
                    string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
                    File.AppendAllText(_logPath, line, new UTF8Encoding(false));
                }
                catch { }
            }
        }
    }

    /// <summary>一键生成用户反馈用完整诊断报告（logs\ds5_diagnostic_*.txt）。</summary>
    public static class DiagnosticReport
    {
        static readonly string[] WatchProcessKeywords =
        {
            "watch_dogs", "DS5Engine", "WatchDogs_DS5", "steam",
            "DS4Windows", "DSX", "DualSenseX", "HidHide", "reWASD",
            "PlayStation", "ViGEm", "BetterJoy", "x360ce", "JoyToKey"
        };

        public static string Generate(
            string appDir,
            string configPath,
            string gameDir,
            string version,
            bool engineRunning,
            bool lastPadConnected,
            string lastPadName,
            string lastPadError)
        {
            string logDir = Path.Combine(appDir, "logs");
            Directory.CreateDirectory(logDir);
            string outPath = Path.Combine(logDir, $"ds5_diagnostic_{DateTime.Now:yyyyMMdd_HHmmss}.txt");

            var sb = new StringBuilder(16384);
            sb.AppendLine("========================================================================");
            sb.AppendLine($"  Watch Dogs 1 x DualSense Diagnostic Report  (v{version})");
            sb.AppendLine($"  Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} (UTC{DateTimeOffset.Now:zzz})");
            sb.AppendLine("========================================================================");
            sb.AppendLine();

            // [1] Environment
            sb.AppendLine("[1] System & Runtime");
            sb.AppendLine($"  OS              : {Environment.OSVersion} (64-bit OS: {Environment.Is64BitOperatingSystem})");
            sb.AppendLine($"  .NET Runtime    : {Environment.Version}");
            sb.AppendLine($"  Administrator   : {IsAdministrator()}");
            sb.AppendLine($"  App Directory   : {RedactUser(appDir)}");
            sb.AppendLine($"  Engine Running  : {engineRunning}");
            sb.AppendLine($"  UI Pad Detected : {lastPadConnected} (Name='{lastPadName}', LastError='{lastPadError}')");
            sb.AppendLine($"  ViGEmBus Driver : {CheckServiceOrDriver("ViGEmBus")}");
            sb.AppendLine($"  HidHide Driver  : {CheckServiceOrDriver("HidHide")}");
            sb.AppendLine();

            // [2] Related / Potential Conflicting Processes
            sb.AppendLine("[2] Related & Controller Processes");
            try
            {
                int found = 0;
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        string pname = p.ProcessName;
                        if (MatchesAny(pname, WatchProcessKeywords))
                        {
                            sb.AppendLine($"  - {pname} (PID={p.Id})");
                            found++;
                        }
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
                if (found == 0) sb.AppendLine("  (none detected)");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  (process scan failed: {ex.Message})");
            }
            sb.AppendLine();

            // [3] Sony HID Enumeration
            sb.AppendLine("[3] Sony HID Devices (VID=0x054C)");
            try
            {
                // 若后台引擎正在运行，只读属性避免干扰运行中的读取线程
                var devs = DualSenseHid.EnumerateSonyHidDiagnostics(testReadWrite: !engineRunning);
                if (devs.Count == 0)
                {
                    sb.AppendLine("  No Sony (VID=0x054C) HID interfaces found.");
                    sb.AppendLine("  Hint: Check USB cable (data-capable), USB port, or HidHide cloaking rules.");
                }
                else
                {
                    for (int i = 0; i < devs.Count; i++)
                    {
                        var d = devs[i];
                        sb.AppendLine($"  #{i + 1}: VID=0x{d.VendorId:X4} PID=0x{d.ProductId:X4} Name='{d.ProductName}'");
                        sb.AppendLine($"       CapsOk={d.CapsOk} UsagePage=0x{d.UsagePage:X4} Usage=0x{d.Usage:X4} InLen={d.InputReportLength} OutLen={d.OutputReportLength}");
                        sb.AppendLine($"       Match={d.IsMatch} TestRW={(!engineRunning)} RW_OK={d.CanOpenReadWrite} (Win32Err={d.OpenRwError})");
                        sb.AppendLine($"       Note={d.Note}");
                        sb.AppendLine($"       Path={d.Path}");
                    }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  (HID scan failed: {ex.Message})");
            }
            sb.AppendLine();

            // [4] Audio Endpoints (WASAPI)
            sb.AppendLine("[4] Active Audio Endpoints (DualSense & Default)");
            DumpAudioEndpoints(sb, DataFlow.Render, "Render (Playback)");
            DumpAudioEndpoints(sb, DataFlow.Capture, "Capture (Microphone)");
            sb.AppendLine();

            // [5] Game & Plugin Status
            sb.AppendLine("[5] Watch Dogs 1 & Plugin Deployment");
            sb.AppendLine($"  Configured GameDir : {RedactUser(gameDir)}");
            bool gameDirValid = !string.IsNullOrWhiteSpace(gameDir) && File.Exists(Path.Combine(gameDir, "bin", "Watch_Dogs.exe"));
            sb.AppendLine($"  GameDir Valid      : {gameDirValid}");
            if (gameDirValid)
            {
                string luaAuto = Path.Combine(gameDir, "data_win64", "mods", "ds5_bridge", "workspace", "domino", "user", "windycity", "mods", "ds5_bridge", "autostart.lua");
                string asiPath = Path.Combine(gameDir, "bin", "zDS5AudioRouter.asi");
                string statePath = Path.Combine(gameDir, "data_win64", "logs", "ds5_state.txt");

                CheckNexusToolsLoader(gameDir, out bool hasAsiLoader, out bool hasNexusTools, out string loaderDetail);
                sb.AppendLine($"  ASI / NexusTools   : {(hasNexusTools ? "Detected" : (hasAsiLoader ? "ASI Loader only (NexusTools missing!)" : "MISSING (Vanilla needs TroploNexusTools to load Lua & ASI!)"))} [{loaderDetail}]");
                sb.AppendLine($"  ds5_bridge Lua     : {(File.Exists(luaAuto) ? "Installed" : "Missing")}");
                sb.AppendLine($"  zDS5AudioRouter    : {(File.Exists(asiPath) ? $"Installed ({new FileInfo(asiPath).Length} bytes)" : "Missing")}");
                if (File.Exists(statePath))
                {
                    var fi = new FileInfo(statePath);
                    sb.AppendLine($"  ds5_state.txt      : Exists (Updated {fi.LastWriteTime:yyyy-MM-dd HH:mm:ss}, {fi.Length} bytes)");
                    sb.AppendLine("  ds5_state.txt head :");
                    foreach (var line in ReadHeadLines(statePath, 40))
                        sb.AppendLine("    " + line);
                }
                else
                {
                    sb.AppendLine("  ds5_state.txt      : Not found (normal if game has not entered world yet)");
                }
            }
            sb.AppendLine();

            string feedback = Path.Combine(logDir, "feedback.log");
            if (File.Exists(feedback))
            {
                sb.AppendLine("Last feedback sample (pid|mode|profile|source 0=default 1=stick 3=wheel 5=ammo|channels|monitor)");
                foreach (var line in ReadHeadLines(feedback, 1)) sb.AppendLine(line);
            }

            // [6] config.ini
            sb.AppendLine("[6] Current config.ini");
            if (!string.IsNullOrEmpty(configPath) && File.Exists(configPath))
            {
                try
                {
                    foreach (var line in File.ReadAllLines(configPath))
                        sb.AppendLine("  " + RedactUser(line));
                }
                catch (Exception ex) { sb.AppendLine($"  (read failed: {ex.Message})"); }
            }
            else
            {
                sb.AppendLine("  (config.ini not found)");
            }
            sb.AppendLine();

            // [7] Engine & UI Logs Tail
            AppendLogTail(sb, "[7] Core Engine Log Tail (logs\\ds5_engine.log)", Path.Combine(logDir, "ds5_engine.log"), 220);
            AppendLogTail(sb, "[8] Previous Engine Log Tail (logs\\ds5_engine.prev.log)", Path.Combine(logDir, "ds5_engine.prev.log"), 80);
            AppendLogTail(sb, "[9] Control Hub UI Log Tail (logs\\ds5_ui.log)", Path.Combine(logDir, "ds5_ui.log"), 120);

            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            return outPath;
        }

        static void DumpAudioEndpoints(StringBuilder sb, DataFlow flow, string title)
        {
            sb.AppendLine($"  --- {title} ---");
            try
            {
                using var en = new MMDeviceEnumerator();
                string defId = "";
                try { using var def = en.GetDefaultAudioEndpoint(flow, Role.Multimedia); defId = def.ID; } catch { }

                foreach (var d in en.EnumerateAudioEndPoints(flow, DeviceState.Active))
                {
                    try
                    {
                        string name = d.FriendlyName;
                        bool isDef = d.ID == defId;
                        bool isDs = HapticEngine.IsDualSenseAudioDevice(d, out bool byHwId);
                        if (!isDef && !isDs) continue;

                        string fmt = "unknown";
                        try
                        {
                            var mix = d.AudioClient.MixFormat;
                            if (mix != null) fmt = $"{mix.SampleRate}Hz / {mix.Channels}ch / {mix.BitsPerSample}bit ({mix.Encoding})";
                        }
                        catch (Exception ex) { fmt = $"MixFormat err: {ex.Message}"; }

                        string tag = (isDs ? (byHwId ? "[DualSense/HwID]" : "[DualSense/Name]") : "") + (isDef ? "[Default]" : "");
                        sb.AppendLine($"  {tag} {name}  |  {fmt}");
                    }
                    catch { }
                    finally { try { d.Dispose(); } catch { } }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  (audio enumeration failed: {ex.Message})");
            }
        }

        /// <summary>
        /// 检测游戏目录 bin\ 下是否安装了 ASI Loader（dinput8.dll 等）与 TroploNexusTools 前置模组加载器。
        /// 纯原版《看门狗1》缺少此前置时不会加载 ds5_bridge 和 zDS5AudioRouter.asi。
        /// </summary>
        public static void CheckNexusToolsLoader(string gameDir, out bool hasAsiLoader, out bool hasNexusTools, out string detail)
        {
            hasAsiLoader = false;
            hasNexusTools = false;
            detail = "none";
            if (string.IsNullOrWhiteSpace(gameDir)) return;

            try
            {
                string binDir = Path.Combine(gameDir, "bin");
                if (!Directory.Exists(binDir)) return;

                var found = new List<string>();
                string[] asiLoaders = { "dinput8.dll", "winmm.dll", "version.dll", "dsound.dll" };
                foreach (var dll in asiLoaders)
                {
                    if (File.Exists(Path.Combine(binDir, dll)))
                    {
                        hasAsiLoader = true;
                        found.Add(dll);
                    }
                }

                foreach (var f in Directory.EnumerateFiles(binDir))
                {
                    string name = Path.GetFileName(f);
                    if (name.IndexOf("NexusTools", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("TroploAsiInjectionHelper", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasNexusTools = true;
                        found.Add(name);
                    }
                }

                if (found.Count > 0) detail = string.Join(", ", found);
            }
            catch { }
        }

        static string CheckServiceOrDriver(string serviceName)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
                if (key == null) return "Not Installed";
                object start = key.GetValue("Start");
                object img = key.GetValue("ImagePath");
                return $"Installed (Start={start}, Image={img})";
            }
            catch (Exception ex)
            {
                return $"Check Error ({ex.Message})";
            }
        }

        static bool IsAdministrator()
        {
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                var p = new WindowsPrincipal(id);
                return p.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        static bool MatchesAny(string text, string[] keywords)
        {
            foreach (var k in keywords)
                if (text.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static string RedactUser(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            try
            {
                string user = Environment.UserName;
                if (!string.IsNullOrEmpty(user) && user.Length >= 2)
                {
                    text = text.Replace($@"Users\{user}", @"Users\<USER>");
                }
            }
            catch { }
            return text;
        }

        static List<string> ReadHeadLines(string path, int maxLines)
        {
            var res = new List<string>();
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                while (!sr.EndOfStream && res.Count < maxLines)
                    res.Add(sr.ReadLine() ?? "");
            }
            catch (Exception ex) { res.Add($"(read failed: {ex.Message})"); }
            return res;
        }

        static void AppendLogTail(StringBuilder sb, string header, string path, int maxLines)
        {
            sb.AppendLine(header);
            if (!File.Exists(path))
            {
                sb.AppendLine("  (log file not found)");
                sb.AppendLine();
                return;
            }
            try
            {
                var ring = new Queue<string>(maxLines + 1);
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                {
                    while (!sr.EndOfStream)
                    {
                        ring.Enqueue(RedactUser(sr.ReadLine() ?? ""));
                        if (ring.Count > maxLines) ring.Dequeue();
                    }
                }
                if (ring.Count == 0) sb.AppendLine("  (empty)");
                else foreach (var l in ring) sb.AppendLine("  " + l);
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  (read failed: {ex.Message})");
            }
            sb.AppendLine();
        }
    }
}
