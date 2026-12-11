using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace WatchDogsDS5
{
    public partial class App : Application
    {
        const string MutexName = "Local\\WatchDogs_DS5_Hub_SingleInstance";
        const string WakeEventName = "Local\\WatchDogs_DS5_Hub_WakeEvent";

        Mutex _instanceMutex;
        EventWaitHandle _wakeEvent;
        volatile bool _shuttingDown;

        protected override void OnStartup(StartupEventArgs e)
        {
            // --snap 离线截图模式允许独立运行，不参与单实例互斥
            bool isSnap = e.Args.Any(a => a.Equals("--snap", StringComparison.OrdinalIgnoreCase));
            if (!isSnap)
            {
                bool createdNew;
                _instanceMutex = new Mutex(true, MutexName, out createdNew);
                if (!createdNew)
                {
                    try
                    {
                        using var ev = EventWaitHandle.OpenExisting(WakeEventName);
                        ev.Set();
                    }
                    catch { }
                    Shutdown();
                    return;
                }

                try
                {
                    _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
                    var wakeThread = new Thread(WakeListenLoop) { IsBackground = true, Name = "ui-wake" };
                    wakeThread.Start();
                }
                catch { }
            }

            base.OnStartup(e);
        }

        void WakeListenLoop()
        {
            while (!_shuttingDown && _wakeEvent != null)
            {
                try
                {
                    if (!_wakeEvent.WaitOne(500)) continue;
                    if (_shuttingDown) break;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        var w = MainWindow;
                        if (w == null) return;
                        w.Show();
                        if (w.WindowState == WindowState.Minimized)
                            w.WindowState = WindowState.Normal;
                        w.Activate();
                        w.Topmost = true;
                        w.Topmost = false;
                        w.Focus();
                    }));
                }
                catch { break; }
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _shuttingDown = true;
            try { _wakeEvent?.Set(); _wakeEvent?.Dispose(); } catch { }
            try { _instanceMutex?.ReleaseMutex(); _instanceMutex?.Dispose(); } catch { }
            base.OnExit(e);
        }
    }
}
