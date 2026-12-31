using Windows.UI.Xaml;

namespace XboxGamingBar
{
    public sealed partial class GamingWidget
    {
        // Fail-open default (true = internal panel assumed active) so a query failure or a
        // pre-BatchGet render never blocks functionality that worked before this gate existed.
        private bool _internalPanelActive = true;

        /// <summary>
        /// True when the built-in panel is the active display right now (vs. docked with only
        /// an external monitor active). Read by the Rotation Quick tile's click handler
        /// (GamingWidget.QuickSettings.Actions.cs) to no-op instead of requesting a change that
        /// only makes sense against the internal panel.
        /// </summary>
        internal bool IsInternalPanelActive => _internalPanelActive;

        /// <summary>
        /// Hides or brings back the Rotation Quick tile (IsTileUnavailable), which only makes
        /// sense against the built-in panel. Called from InternalPanelActiveProperty whenever the
        /// helper pushes a new value (dock/undock) and once after the initial BatchGet completes.
        /// </summary>
        internal void ApplyInternalPanelActiveGate(bool internalActive)
        {
            _internalPanelActive = internalActive;
            UpdateAmdCards();
            UpdateQuickSettingsTileStates();
        }

        /// <summary>
        /// True while games run on an external graphics card that isn't from AMD. AMD's driver
        /// features do nothing there, as they only reach games that its own driver draws.
        /// </summary>
        private bool IsOtherMakersCardInUse
        {
            get
            {
                string state = GetEgpuStatePart(0);
                return (state == "Connected" || state == "Ejecting") && GetEgpuStatePart(3) != "AMD";
            }
        }

        /// <summary>
        /// Whether the AMD feature of a Quick tile can't do anything now, because of the external
        /// graphics card. Its setting is left alone, so it works as before without the card.
        /// </summary>
        private bool IsAmdFeatureIdle(string tileId)
        {
            switch (tileId)
            {
                case "RSR":
                case "RIS":
                case "AntiLag":
                case "RadeonChill":
                case FsrTileId:
                    return IsOtherMakersCardInUse;

                // AFMF runs on the graphics that show the picture. On the built-in screen those
                // are AMD's, whichever card draws the game.
                case "AFMF":
                    return IsOtherMakersCardInUse && !_internalPanelActive;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Hides the AMD cards of the Display tab together with their Quick tiles.
        /// </summary>
        private void UpdateAmdCards()
        {
            var visibility = IsOtherMakersCardInUse ? Visibility.Collapsed : Visibility.Visible;
            AMDRadeonSuperResolutionCard.Visibility = visibility;
            AMDRadeonAntiLagCard.Visibility = visibility;
            AMDRadeonBoostCard.Visibility = visibility;
            AMDRadeonChillCard.Visibility = visibility;
            AMDImageSharpeningCard.Visibility = visibility;
            AMDFluidMotionFrameCard.Visibility = IsAmdFeatureIdle("AFMF") ? Visibility.Collapsed : Visibility.Visible;
            AMDCardsHiddenText.Visibility = IsOtherMakersCardInUse ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
