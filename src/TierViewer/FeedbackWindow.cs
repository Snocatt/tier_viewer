using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>
/// Help → Send feedback: opens the feedback form or a GitHub issue form in the web browser. The app itself sends
/// nothing; the links carry only the app and Windows versions, which the person sees and can change before sending.
/// </summary>
public sealed class FeedbackWindow : Window
{
    /// <summary>The public Google Form (no sign-in). Empty hides its button.</summary>
    const string FormUrl = "https://docs.google.com/forms/d/e/1FAIpQLSf5OKcFi5wzN3RxXZJV4T-GDUMI5Ltz04uHzz1lpvLv0edpzQ/viewform";
    /// <summary>The form's version question, filled in through the link ("entry.123456").</summary>
    const string FormVersionField = "entry.597172865";

    static string Versions
    {
        get
        {
            var app = typeof(FeedbackWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
            var build = Environment.OSVersion.Version.Build;
            return $"{AppInfo.Name} {app}, Windows {(build >= 22000 ? 11 : 10)} ({build})";
        }
    }

    public FeedbackWindow()
    {
        Title = L.T("feedback.title", "Send feedback");
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Ui.Dress(this);

        var version = Uri.EscapeDataString(Versions);
        var page = new StackPanel { Margin = new Thickness(24, 20, 24, 18) };
        page.Children.Add(new TextBlock
        {
            Text = L.T("feedback.intro", "Found a bug or have an idea? Korean and English are both fine. Your web browser opens, and nothing is sent until you press send there."),
            TextWrapping = TextWrapping.Wrap,
        });

        if (FormUrl.Length > 0)
        {
            page.Children.Add(Ui.Heading(L.T("feedback.form", "Feedback form"), size: 14));
            page.Children.Add(Ui.Note(L.T("feedback.formNote", "No account needed. Only the developer reads it.")));
            page.Children.Add(Row(Ui.Btn(L.T("feedback.openForm", "Open the form"),
                () => Open(FormVersionField.Length > 0 ? $"{FormUrl}?usp=pp_url&{FormVersionField}={version}" : FormUrl), padX: 12)));
        }

        page.Children.Add(Ui.Heading("GitHub", size: 14));
        page.Children.Add(Ui.Note(L.T("feedback.githubNote", "Needs a GitHub account. Everyone can read it, so leave out file names, folder paths and pictures you want to keep private.")));
        page.Children.Add(Row(
            Ui.Btn(L.T("feedback.bug", "Report a bug"), () => Open($"{AboutWindow.RepoUrl}/issues/new?template=bug_report.yml&version={version}"), padX: 12),
            Ui.Btn(L.T("feedback.idea", "Suggest a feature"), () => Open($"{AboutWindow.RepoUrl}/issues/new?template=feature_request.yml&version={version}"), padX: 12)));

        page.Children.Add(Ui.Note(L.F("feedback.version", "Filled in for you: {0}", Versions), top: 16, bottom: 0));
        if (File.Exists(Crash.LogPath))
        {
            page.Children.Add(Ui.Note(L.T("feedback.logNote", "If the app showed an error, the end of the error log helps. Read it first: it can contain file names and your Windows user name."), top: 10, bottom: 2));
            page.Children.Add(Row(Ui.Link(L.T("feedback.log", "Show the error log in its folder"), ShowLog)));
        }

        var close = new Button { Content = L.T("feedback.close", "Close"), IsCancel = true };
        close.Click += (_, _) => Close();
        page.Children.Add(Ui.Buttons(close));
        Content = page;
    }

    static StackPanel Row(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in buttons) row.Children.Add(b);
        return row;
    }

    void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex)
        {
            Crash.Log("open feedback page", ex);
            MessageBox.Show(this, L.T("feedback.noBrowser", "Could not open the web browser. The address is:") + "\n\n" + url, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    static void ShowLog()
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Crash.LogPath}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Crash.Log("show crash log", ex); }
    }
}
