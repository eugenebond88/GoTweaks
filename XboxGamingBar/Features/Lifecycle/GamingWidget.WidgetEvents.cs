using Microsoft.Gaming.XboxGameBar;
using Microsoft.Gaming.XboxGameBar.Input;
using Microsoft.UI.Xaml.Controls;
using NLog;
using Shared.Data;
using Shared.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Windows.Graphics.Display;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Windows.System.Power;
using Windows.Storage;
using Windows.System;
using Windows.UI.Xaml.Input;
using System.Runtime.InteropServices;
using Windows.UI;
using XboxGamingBar.Data;
using XboxGamingBar.Event;
using XboxGamingBar.IPC;
using XboxGamingBar.QuickSettings;
using Shared.Enums;

namespace XboxGamingBar
{
    public sealed partial class GamingWidget
    {

        private async void GamingWidget_RequestedThemeChanged(XboxGameBarWidget sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                SetBackgroundColor();
            });
        }

        private async void GamingWidget_SettingsClicked(XboxGameBarWidget sender, object args)
        {
            await widget.ActivateSettingsAsync();
        }

        private bool hasAppliedInitialSize = false;
        private bool needsFullHeight = true;
        private double lastScreenHeight = 0; // in view units, so a new display scale counts as a change too
        private bool isScreenSmaller; // than before the last change
        private int resolutionSwitches;

        private void GamingWidget_VisibleChanged(XboxGameBarWidget sender, object args)
        {
            try
            {
                bool isVisible = sender?.Visible ?? false;
                Logger.Info($"GamingWidget_VisibleChanged: Visible={isVisible}, DisplayMode={sender?.GameBarDisplayMode.ToString() ?? "Unknown"}");
                UpdateGameBarForegroundSignal("VisibleChanged");

                // Put gamepad focus on the active tab so the pad can navigate immediately on
                // open — but only if nothing is focused yet, so we never steal focus from a
                // user already interacting. Deferred so layout has settled first.
                if (isVisible)
                {
                    // Re-paint the Legion controller battery/connection/VID:PID display on every
                    // open. The underlying property values are usually already correct by now (the
                    // real battery reading typically arrives 180ms-1s after the widget's first
                    // BatchGet on a cold helper start), but the very first live-push repaint attempt
                    // can lose the race against the widget's own startup/dispatcher churn and throw
                    // RPC_E_WRONG_THREAD, which UpdateLegionControllerBatteryDisplay's catch block
                    // silently swallows - leaving the UI stuck on stale/blank values even though the
                    // data itself is fine. This gives the paint a guaranteed second chance on the
                    // next open instead of requiring the user to notice and manually reopen.
                    // Game Bar raises this event on another thread, so it has to go through the dispatcher.
                    _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                    {
                        UpdateLegionControllerBatteryDisplay();
                        UpdateLegionControllerVidPidDisplay();
                    });

                    var ignoreFocus = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () =>
                    {
                        // Anchor gamepad focus on open — UNCONDITIONALLY. Earlier
                        // heuristics ("only when focus is null / on a ScrollViewer")
                        // kept missing whatever non-visual element Game Bar actually
                        // parks focus on, so users still needed a touch tap or an A
                        // press before the nav bar showed focus (field feedback
                        // 2026-07-28 round 2). On the open transition there is no user
                        // focus state worth preserving — the nav strip is always the
                        // right starting point.
                        {
                            // Analog LT/RT poll only runs while the widget is visible.
                            StartAnalogTriggerPoll();
                            // Default-tab preference applies on every open, BEFORE the
                            // focus anchor so the anchor lands on the right pill.
                            ApplyDefaultTabOnOpen();
                            var focused = FocusManager.GetFocusedElement();
                            Logger.Info($"Open-anchor: focus was on {(focused == null ? "null" : focused.GetType().Name)}; anchoring to active nav item");
                            FocusActiveNavItem();
                        }
                    });
                }
                else
                {
                    SendWidgetHasInput(false);
                    // Hidden: stop the analog LT/RT poll so the widget doesn't touch
                    // Windows.Gaming.Input at all while a game has the controller.
                    var ignoreStop = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => StopAnalogTriggerPoll());
                }

                if (isVisible)
                {
                    _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => FitHeightToScreen());
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"GamingWidget_VisibleChanged failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Gives the widget its full height when it opens for the first time, and again once the
        /// screen has changed. Game Bar shrinks the window to fit a smaller screen (the built-in one
        /// after the external monitor is gone) but never makes it taller again by itself. After a
        /// lower resolution on the same screen it doesn't even shrink it, which cuts off the lower part.
        /// Has to run on the UI thread.
        /// </summary>
        /// <param name="newResolution">Set when the resolution changes, like "1920x1080".</param>
        private async void FitHeightToScreen(string newResolution = null)
        {
            try
            {
                // Noted right away too, so that closing the widget again within the delay doesn't lose it.
                NoteScreenChange();

                // The helper reports a new resolution once the screen has it. If the widget itself asked
                // for it, the screen is only about to switch, and Game Bar goes by the old size until a
                // while after that. It would accept a height that is cut off or refuse one that fits.
                bool isSwitching = newResolution != null && newResolution != GetScreenResolution();
                int request = isSwitching ? ++resolutionSwitches : resolutionSwitches;

                // Let Game Bar finish restoring its own layout first.
                await Task.Delay(isSwitching ? 3000 : 500);
                if (request != resolutionSwitches) return; // switched again, that one does it
                NoteScreenChange();
                if (!needsFullHeight || widget == null || !widget.Visible) return;
                needsFullHeight = false;

                const double fullHeight = 1080;
                const double minHeight = 520; // as in Package.appxmanifest
                const double step = 40;
                var before = Window.Current.Bounds;
                double width = hasAppliedInitialSize ? before.Width : 464;
                hasAppliedInitialSize = true;

                // Game Bar cuts the height so that the widget ends above the bottom of the screen, but
                // only if it is asked for another height than the widget has.
                bool mayBeCutOff = isScreenSmaller || before.Height >= lastScreenHeight;
                if (mayBeCutOff) await widget.TryResizeWindowAsync(new Size(width, Math.Max(minHeight, Math.Min(before.Height, lastScreenHeight) - step)));

                // It refuses a height above that of the screen, so go down until one fits.
                double height = fullHeight;
                bool success = await widget.TryResizeWindowAsync(new Size(width, height));
                if (!success)
                {
                    double lowest = mayBeCutOff ? minHeight : before.Height + 1;
                    for (height = Math.Min(fullHeight, lastScreenHeight) - step; height >= lowest; height -= step)
                    {
                        success = await widget.TryResizeWindowAsync(new Size(width, height));
                        if (success) break;
                    }
                }

                Logger.Info($"FitHeightToScreen: screen height {lastScreenHeight}, window was {before.Width}x{before.Height}, " +
                    (success ? $"asked for {width}x{height}" : "no better size fits"));
            }
            catch (Exception ex)
            {
                Logger.Warn($"FitHeightToScreen failed: {ex.Message}");
            }
        }

        private static string GetScreenResolution()
        {
            var display = DisplayInformation.GetForCurrentView();
            return $"{display.ScreenWidthInRawPixels}x{display.ScreenHeightInRawPixels}";
        }

        private void NoteScreenChange()
        {
            var display = DisplayInformation.GetForCurrentView();
            double screenHeight = Math.Round(display.ScreenHeightInRawPixels / display.RawPixelsPerViewPixel);
            if (screenHeight == lastScreenHeight) return;

            isScreenSmaller = screenHeight < lastScreenHeight;
            lastScreenHeight = screenHeight;
            needsFullHeight = true;
        }

        private void GamingWidget_GameBarDisplayModeChanged(XboxGameBarWidget sender, object args)
        {
            try
            {
                Logger.Info($"GamingWidget_GameBarDisplayModeChanged: DisplayMode={sender?.GameBarDisplayMode.ToString() ?? "Unknown"}, Visible={sender?.Visible ?? false}");
                UpdateGameBarForegroundSignal("GameBarDisplayModeChanged");
            }
            catch (Exception ex)
            {
                Logger.Error($"GamingWidget_GameBarDisplayModeChanged failed: {ex.Message}");
            }
        }

        private void UpdateGameBarForegroundSignal(string source)
        {
            try
            {
                bool widgetVisible = widget?.Visible ?? false;
                XboxGameBarDisplayMode displayMode = widget?.GameBarDisplayMode ?? XboxGameBarDisplayMode.Foreground;

                // Full Game Bar visibility signal:
                // - true when the overlay is foreground (even if this specific widget tab is not selected)
                // - false when app is backgrounded or Game Bar is not in foreground mode
                bool gameBarForeground = !appIsInBackground && displayMode == XboxGameBarDisplayMode.Foreground;
                isForeground.ForceSetValue(gameBarForeground);
                isGameBarInFront = gameBarForeground;
                if (!gameBarForeground) SendWidgetHasInput(false);

                Logger.Info($"GameBar foreground signal update ({source}): value={gameBarForeground}, displayMode={displayMode}, widgetVisible={widgetVisible}, appBackground={appIsInBackground}");
            }
            catch (Exception ex)
            {
                Logger.Warn($"UpdateGameBarForegroundSignal failed ({source}): {ex.Message}");
            }
        }

    }
}
