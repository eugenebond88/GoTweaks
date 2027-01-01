using System;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Foundation.Collections;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace XboxGamingBar
{
    /// <summary>
    /// The About card on the System tab. The update check in it is in GamingWidget.GoTweaksUpdate.cs.
    /// </summary>
    public sealed partial class GamingWidget
    {
        private const string ProjectUrl = "https://github.com/eugenebond88/GoTweaks";

        private bool isAboutExpanded = false;

        // The same form as in the release names, which leave out the last number.
        private static string ShortVersion
        {
            get
            {
                var version = Package.Current.Id.Version;
                return $"{version.Major}.{version.Minor}.{version.Build}";
            }
        }

        private void AboutExpandButton_Click(object sender, RoutedEventArgs e)
        {
            isAboutExpanded = !isAboutExpanded;
            AboutVersionText.Text = ShortVersion;
            AboutContent.Visibility = isAboutExpanded ? Visibility.Visible : Visibility.Collapsed;
            AboutExpandIcon.Glyph = isAboutExpanded ? "\uE70E" : "\uE70D";
        }

        private void ReportProblemButton_Click(object sender, RoutedEventArgs e)
        {
            // "version" is the id of that field in .github/ISSUE_TEMPLATE/bug_report.yml.
            OpenProjectPage(ReportProblemButton, "Report a problem", $"/issues/new?template=bug_report.yml&version={ShortVersion}");
        }

        private void WhatsNewButton_Click(object sender, RoutedEventArgs e)
        {
            OpenProjectPage(WhatsNewButton, "What's new", "/releases");
        }

        /// <summary>
        /// Opens a page of the project in the browser. The button shows how it went for a moment,
        /// because Game Bar can cover the browser.
        /// </summary>
        private async void OpenProjectPage(Button button, string label, string page)
        {
            if ((string)button.Content != label) return; // still busy with the last press
            button.Content = "Opening...";

            bool opened = false;
            try
            {
                // Game Bar doesn't let a widget open the browser, so the helper does it.
                var answer = await App.SendMessageAsync(new ValueSet { { "LaunchUrl", ProjectUrl + page } });
                opened = answer != null && answer.TryGetValue("Success", out object success) && success is true;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Opening {page} failed: {ex.Message}");
            }

            button.Content = opened ? "Opened in browser" : "Couldn't open it";
            await Task.Delay(2000);
            button.Content = label;
        }
    }
}
