using System;

namespace XboxGamingBarHelper.Devices.Libraries.Legion
{
    /// <summary>What <see cref="DesktopControls"/> needs from the rest of the helper.</summary>
    internal interface IDesktopControlsTarget
    {
        /// <summary>The switch as the widget shows it.</summary>
        bool Active { get; set; }

        /// <summary>Off only because a game runs.</summary>
        bool Paused { get; set; }

        /// <summary>The widget knows the layouts best and sends them once the switch changes.</summary>
        bool WidgetConnected { get; }

        /// <summary>The controller settings in use, as text.</summary>
        string CurrentLayout { get; }

        /// <summary>Whether the controller has this layout.</summary>
        bool Has(string layout);

        /// <param name="layout">Null for the built-in one.</param>
        void ApplyDesktop(string layout);

        /// <param name="layout">The desktop layout that has to go.</param>
        /// <param name="force">Write it even if it seems to be in use.</param>
        void ApplyNormal(string layout, bool force);

        void Load(out bool on, out string layout);

        void Save(bool on, string layout);
    }

    /// <summary>
    /// Desktop Controls makes the controller a mouse and keyboard. This pauses it while a game
    /// runs, and keeps the layout for the time without the widget.
    /// </summary>
    internal sealed class DesktopControls
    {
        // A game can be gone for a moment, for example while it changes its window.
        private static readonly TimeSpan ResumeDelay = TimeSpan.FromSeconds(3);

        // Windows may have put the widget to sleep. Then the layout is applied without it.
        private static readonly TimeSpan WidgetTime = TimeSpan.FromSeconds(3);

        private readonly object sync = new object();
        private readonly IDesktopControlsTarget target;

        private string layout;
        private bool on;
        private bool saveNeeded;
        private bool started;
        private bool switching;

        // The controller remembers its layout, so after a start it may still have the desktop one.
        private bool layoutUnknown;

        private int lastGame;
        private DateTime? gameGoneSince;
        private DateTime? applyAt;

        public DesktopControls(IDesktopControlsTarget target)
        {
            this.target = target;
            target.Load(out on, out layout);
        }

        public bool Active => target.Active;

        /// <summary>True if the controller settings from the widget don't belong in the profile.</summary>
        public bool OwnsLayout => target.Active || (!started && on);

        /// <summary>Call after the profile was applied at startup.</summary>
        public void Start()
        {
            lock (sync)
            {
                // It comes on in Update, unless a game runs.
                started = true;
                layoutUnknown = on;
                Set(active: false, paused: on);
            }
        }

        /// <summary>Call about once a second, and when the game changes.</summary>
        /// <param name="game">Process id of the running game, 0 if there is none.</param>
        public void Update(int game, DateTime now)
        {
            lock (sync)
            {
                if (!started) return;

                if (game != 0)
                {
                    gameGoneSince = null;
                    if (game != lastGame)
                    {
                        // Only at its start: switched on during a game, it stays on.
                        lastGame = game;
                        if (target.Active) Switch(active: false, paused: true, now);
                        else if (target.Paused && layoutUnknown) target.ApplyNormal(layout, force: true);
                        layoutUnknown = false;
                    }
                }
                else if (target.Paused)
                {
                    if (gameGoneSince == null) gameGoneSince = now;
                    if (now - gameGoneSince >= ResumeDelay)
                    {
                        lastGame = 0;
                        Switch(active: true, paused: false, now);
                    }
                }

                ApplyWhenDue(now);

                if (saveNeeded)
                {
                    saveNeeded = false;
                    target.Save(on, layout);
                }
            }
        }

        /// <summary>The switch without the widget, which sends the layout otherwise.</summary>
        public void Toggle(DateTime now)
        {
            lock (sync)
            {
                Switch(!target.Active, paused: false, now);
                applyAt = now;
                ApplyWhenDue(now);
            }
        }

        /// <summary>Call when <see cref="IDesktopControlsTarget.Active"/> has changed.</summary>
        public void OnSwitchChanged()
        {
            lock (sync)
            {
                if (switching) return;

                // The user did it, so it counts from here on, also after the game.
                applyAt = null;
                if (target.Paused) target.Paused = false;
                Remember(target.Active);
            }
        }

        /// <summary>Call when the widget has changed a controller setting.</summary>
        public void OnLayoutChanged()
        {
            lock (sync)
            {
                if (!target.Active) return;
                layout = target.CurrentLayout;
                saveNeeded = true;
            }
        }

        private void Switch(bool active, bool paused, DateTime now)
        {
            Set(active, paused);
            gameGoneSince = null;
            layoutUnknown = false;
            applyAt = target.WidgetConnected ? now + WidgetTime : now;
        }

        private void Set(bool active, bool paused)
        {
            switching = true;
            try
            {
                target.Paused = paused;
                target.Active = active;
            }
            finally
            {
                switching = false;
            }
            Remember(active || paused);
        }

        private void Remember(bool isOn)
        {
            if (on == isOn) return;
            on = isOn;
            saveNeeded = true;
        }

        private void ApplyWhenDue(DateTime now)
        {
            if (applyAt == null || now < applyAt) return;
            applyAt = null;

            if (!target.Active)
            {
                if (target.Has(layout)) target.ApplyNormal(layout, force: false);
            }
            else if (!target.Has(layout))
            {
                target.ApplyDesktop(layout);
                layout = target.CurrentLayout;
                saveNeeded = true;
            }
        }
    }
}
