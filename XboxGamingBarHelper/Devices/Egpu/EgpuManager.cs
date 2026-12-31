using Shared.Enums;
using System;
using System.Threading;
using System.Threading.Tasks;
using XboxGamingBarHelper.Core;
using XboxGamingBarHelper.Performance;
using XboxGamingBarHelper.Services;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.Devices.Egpu
{
    /// <summary>
    /// Tells the widget whether an external graphics card is plugged in, and ejects or
    /// reconnects it on request.
    /// </summary>
    internal class EgpuManager : Manager
    {
        private const int NoticeMs = 15000;

        private readonly PerformanceManager performanceManager;
        private readonly SettingsManager settingsManager;

        public readonly EgpuStateProperty State;
        public readonly EgpuFullPowerProperty FullPower;
        public readonly EgpuFullPowerActiveProperty FullPowerActive;

        /// <summary>A card is plugged in and Windows uses it.</summary>
        public bool CardRunning { get; private set; }

        private int busy;              // 1 while an eject or connect runs
        private string notice = "";    // why the last request failed, shown on the tile for a while
        private int noticeSince;

        public EgpuManager(PerformanceManager performanceManager, SettingsManager settingsManager)
        {
            this.performanceManager = performanceManager;
            this.settingsManager = settingsManager;
            State = new EgpuStateProperty(this);
            FullPower = new EgpuFullPowerProperty(this);
            FullPowerActive = new EgpuFullPowerActiveProperty(this);
            Refresh();
        }

        /// <summary>Called every second by the main loop. One check takes well under 1 ms.</summary>
        public override void Update()
        {
            base.Update();
            if (Volatile.Read(ref busy) != 0) return;
            Refresh();
            Program.UpdateEgpuFullPower(CardRunning);
        }

        public void Request(string action, bool gameBarOpen)
        {
            bool eject = action == "eject";
            if (!eject && action != "connect")
            {
                Logger.Warn($"eGPU: unknown action '{action}'");
                return;
            }
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                Logger.Info($"eGPU: {action} ignored, another request is still running");
                return;
            }

            // Windows can take several seconds, which must not block the pipe or the main loop.
            Task.Run(() =>
            {
                try { Run(eject, gameBarOpen); }
                catch (Exception ex) { Logger.Error(ex, $"eGPU: {action} failed"); }
                finally
                {
                    Volatile.Write(ref busy, 0);
                    Refresh();
                }
            });
        }

        private void Run(bool eject, bool gameBarOpen)
        {
            notice = "";
            var card = EgpuDevice.Find();
            if (card == null || card.Running != eject)
            {
                Logger.Info($"eGPU: nothing to do for {(eject ? "eject" : "connect")} (card: {card?.Name ?? "none"}, running: {card?.Running})");
                return;
            }

            State.Publish(eject ? "Ejecting" : "Connecting", card, "");
            if (gameBarOpen && !CloseGameBar())
            {
                Logger.Warn("eGPU: Game Bar did not close, leaving the card alone");
                ShowNotice("Try again");
                return;
            }

            string detail;
            bool ok;
            try
            {
                performanceManager?.ReleaseGpuSensors();
                ok = eject
                    ? EgpuDevice.Eject(card.InstanceId, out detail)
                    : EgpuDevice.Connect(card.InstanceId, out detail);
            }
            finally
            {
                performanceManager?.RestoreGpuSensors();
            }
            if (ok)
            {
                Logger.Info($"eGPU: {(eject ? "ejected" : "connected")} {card.Name} ({detail})");
                return;
            }

            Logger.Warn($"eGPU: could not {(eject ? "eject" : "connect")} {card.Name} ({detail})");
            ShowNotice(eject ? "In use" : "Replug it");
            // The screens didn't change, so it is safe to show the tile again.
            if (gameBarOpen) Program.SendKeyboardShortcut("Win+G");
        }

        /// <summary>
        /// Ejecting or connecting moves the desktop to another screen if a monitor is plugged into
        /// the card. If Game Bar is open at that moment, it can end up moving its window forever
        /// and lock up the taskbar with it (seen on Windows 11 26300).
        /// </summary>
        private bool CloseGameBar()
        {
            Program.SendKeyboardShortcut("Win+G");
            for (int waited = 0; settingsManager.IsForeground.Value; waited += 100)
            {
                if (waited >= 4000) return false;
                Thread.Sleep(100);
            }
            Thread.Sleep(1000); // let the closing animation finish
            return true;
        }

        private void ShowNotice(string text)
        {
            notice = text;
            noticeSince = Environment.TickCount;
        }

        private void Refresh()
        {
            var card = EgpuDevice.Find();
            CardRunning = card?.Running == true;
            WindowsGameMode.Update(CardRunning);
            if (notice.Length > 0 && Environment.TickCount - noticeSince > NoticeMs) notice = "";
            State.Publish(card?.Running == true ? "Connected" : "Ejected", card, notice);
        }
    }

    /// <summary>
    /// "state|card name|notice|maker". The state is Connected, Ejected, Ejecting or Connecting. The
    /// maker is AMD or empty. The whole value is empty when no external graphics card is plugged in.
    /// Read-only for the widget.
    /// </summary>
    internal class EgpuStateProperty : HelperProperty<string, EgpuManager>
    {
        public EgpuStateProperty(EgpuManager inManager) : base("", null, Function.EgpuState, inManager)
        {
        }

        public void Publish(string state, EgpuDevice.Info card, string notice)
        {
            string value = card == null ? "" : $"{state}|{card.Name.Replace('|', ' ')}|{notice}|{(card.IsAmd ? "AMD" : "")}";
            if (value == Value) return;
            Logger.Info($"eGPU state: '{value}'");
            SetValue(value); // also sends it to the widget
        }
    }

    /// <summary>The switch for full power while an external graphics card is connected.</summary>
    internal class EgpuFullPowerProperty : HelperProperty<bool, EgpuManager>
    {
        private const string SettingsKey = "EgpuFullPower";

        public EgpuFullPowerProperty(EgpuManager inManager)
            : base(!LocalSettingsHelper.TryGetValue<bool>(SettingsKey, out var on) || on, null, Function.EgpuFullPower, inManager)
        {
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            LocalSettingsHelper.SetValue(SettingsKey, Value);
            Logger.Info($"Full power with eGPU switched {(Value ? "on" : "off")}");
            base.NotifyPropertyChanged(propertyName);
        }
    }

    /// <summary>Whether full power is in use now. Read-only for the widget.</summary>
    internal class EgpuFullPowerActiveProperty : HelperProperty<bool, EgpuManager>
    {
        public EgpuFullPowerActiveProperty(EgpuManager inManager) : base(false, null, Function.EgpuFullPowerActive, inManager)
        {
        }

        public void Publish(bool active)
        {
            if (active != Value) SetValue(active); // also sends it to the widget
        }
    }
}
