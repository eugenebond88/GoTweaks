using System;
using System.Collections.Generic;
using System.Linq;

namespace XboxGamingBar
{
    /// <summary>The pages of the setup guide, in their order.</summary>
    internal enum SetupGuidePage
    {
        Welcome,
        Programs,
        LegionSpace,
        LegionButtons,
        FirstPlace,
        PowerLimit,
        PowerMode,
        FsrUpgrade,
        Overlay,
        ChargeLimit,
        Finished,
    }

    /// <summary>What decides which pages make sense on this device.</summary>
    internal sealed class SetupGuideDevice
    {
        public bool ProgramsMissing;
        public bool HasLegionSpace;
        public bool IsLegion;
        public bool OffersFsrUpgrade;
        public bool HasOverlay;
    }

    /// <summary>
    /// The course of the setup guide: which pages there are, which one is open and what is
    /// suggested. Knows nothing of the controls, see GamingWidget.SetupGuide.cs for those.
    /// </summary>
    internal sealed class SetupGuide
    {
        // The actions of a Legion button, as numbered on the Legion tab.
        public const int ActionDisabled = 0;
        public const int ActionGuide = 1;
        public const int ActionShortcut = 2;
        public const int ActionCommand = 3;
        public const int ActionOpenGoTweaks = 4;
        public const int ActionDesktopControls = 5;
        public const int ActionTouchKeyboard = 6;
        public const int ActionControllerEmulation = 7;

        private static readonly SetupGuidePage[] AllPages = (SetupGuidePage[])Enum.GetValues(typeof(SetupGuidePage));

        private readonly HashSet<SetupGuidePage> answered = new HashSet<SetupGuidePage>();

        public SetupGuide(bool firstRun)
        {
            FirstRun = firstRun;
        }

        /// <summary>True on a new install. Otherwise the user started the guide again.</summary>
        public bool FirstRun { get; }

        public SetupGuidePage Page { get; private set; } = SetupGuidePage.Welcome;

        /// <summary>Can change on the way, for example when a missing program was installed.</summary>
        public SetupGuideDevice Device { get; set; } = new SetupGuideDevice();

        public bool CanGoBack => Page != SetupGuidePage.Welcome;

        /// <summary>There is nothing to skip on the page with the programs, and the last one ends the guide.</summary>
        public bool CanSkip => Page != SetupGuidePage.Programs && Page != SetupGuidePage.Finished;

        /// <summary>
        /// On a new install a page starts with the suggestion. When started again it shows what
        /// is set, so that going through the pages changes nothing.
        /// </summary>
        public bool UseSuggestion => FirstRun && !answered.Contains(Page);

        /// <summary>The number of questions, without the first and the last page.</summary>
        public int StepCount => Steps.Count();

        /// <summary>The number of this question, or 0 on the first and the last page.</summary>
        public int Step => Steps.ToList().IndexOf(Page) + 1;

        /// <summary>The settings the user has chosen, in the order of the pages.</summary>
        public IEnumerable<SetupGuidePage> ChosenSettings => Steps.Where(page => page != SetupGuidePage.Programs && answered.Contains(page));

        private IEnumerable<SetupGuidePage> Steps => AllPages.Where(page => IsQuestion(page) && IsShown(page));

        /// <summary>Goes on. The page counts as answered unless it was skipped.</summary>
        public void Next(bool skip)
        {
            if (!skip && IsQuestion(Page)) answered.Add(Page);
            var next = AllPages.Where(page => page > Page && IsShown(page));
            if (next.Any()) Page = next.First();
        }

        public void Back()
        {
            var previous = AllPages.Where(page => page < Page && IsShown(page));
            if (previous.Any()) Page = previous.Last();
        }

        /// <summary>The guide as text, so that it goes on where it was after Game Bar was closed.</summary>
        public string Save()
        {
            return $"{(FirstRun ? "first" : "again")};{Page};{string.Join(",", answered.OrderBy(page => page))}";
        }

        /// <summary>Returns null if the text is no saved guide.</summary>
        public static SetupGuide Load(string text)
        {
            var parts = (text ?? "").Split(';');
            if (parts.Length != 3 || (parts[0] != "first" && parts[0] != "again")) return null;
            if (!TryParsePage(parts[1], out var current)) return null;

            var guide = new SetupGuide(parts[0] == "first") { Page = current };
            foreach (var name in parts[2].Split(','))
            {
                if (TryParsePage(name, out var page) && IsQuestion(page)) guide.answered.Add(page);
            }
            return guide;
        }

        /// <summary>
        /// The actions to choose from. Shortcuts and commands need more input and are left to
        /// the Legion tab, but one that is set can stay.
        /// </summary>
        public static List<int> GetButtonActions(int current)
        {
            var actions = new List<int>
            {
                ActionDisabled, ActionGuide, ActionOpenGoTweaks, ActionDesktopControls, ActionTouchKeyboard, ActionControllerEmulation,
            };
            if (current == ActionShortcut || current == ActionCommand) actions.Insert(2, current);
            return actions;
        }

        /// <summary>
        /// The action to start with. What the user has set already stays, and Guide does nothing
        /// without the controller driver.
        /// </summary>
        public int GetButtonAction(bool isLegionL, int current, bool hasControllerDriver)
        {
            if (!UseSuggestion || current != ActionDisabled) return current;
            if (!isLegionL) return ActionOpenGoTweaks;
            return hasControllerDriver ? ActionGuide : current;
        }

        private static bool IsQuestion(SetupGuidePage page)
        {
            return page != SetupGuidePage.Welcome && page != SetupGuidePage.Finished;
        }

        private static bool TryParsePage(string name, out SetupGuidePage page)
        {
            foreach (var candidate in AllPages)
            {
                if (candidate.ToString() != name) continue;
                page = candidate;
                return true;
            }
            page = SetupGuidePage.Welcome;
            return false;
        }

        /// <summary>A page that is open or answered stays, also if its reason is gone.</summary>
        private bool IsShown(SetupGuidePage page)
        {
            if (page == Page || answered.Contains(page)) return true;
            switch (page)
            {
                case SetupGuidePage.Programs: return Device.ProgramsMissing;
                case SetupGuidePage.LegionSpace: return Device.HasLegionSpace;
                case SetupGuidePage.LegionButtons: return Device.IsLegion;
                case SetupGuidePage.PowerLimit: return Device.IsLegion;
                case SetupGuidePage.FsrUpgrade: return Device.OffersFsrUpgrade;
                case SetupGuidePage.Overlay: return Device.HasOverlay;
                case SetupGuidePage.ChargeLimit: return Device.IsLegion;
                default: return true;
            }
        }
    }
}
