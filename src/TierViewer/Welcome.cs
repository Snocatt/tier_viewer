using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TierViewer;

/// <summary>The first start of a new install: one small window that asks whether Tier Player should remember
/// (personal mode on every start) and offers the short guide. Existing installs never see it.</summary>
public static class Welcome
{
    /// <summary>True when this start should show the welcome (a new install that hasn't answered yet).</summary>
    public static bool Due => !Settings.Current.Existing && !Settings.Current.Welcomed;

    /// <summary>Shows the window and applies the choice. Returns true when the guide should start.</summary>
    public static bool Show(Window owner)
    {
        var s = Settings.Current;
        var w = new Window
        {
            Title = AppInfo.Name, Owner = owner, Width = 540, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        Ui.Dress(w);
        var page = new StackPanel { Margin = new Thickness(24, 18, 24, 18) };
        page.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/logo_wide.png")),
            Height = 40, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6),
        });
        page.Children.Add(Ui.Note(L.T("welcome.intro", "Watch, rate each file into a tier, and play only the tiers you want."), top: 2));

        page.Children.Add(Ui.Heading(L.T("welcome.rememberQ", "Should Tier Player remember what you watch?"), top: 12, size: 15));
        bool? remember = null;
        Button go = null!, skip = null!;
        var yes = Choice(L.T("welcome.remember", "Remember"),
            L.T("welcome.rememberNote", "Continue where you left off, keep a list of recent files, show covers."));
        var no = Choice(L.T("welcome.dontRemember", "Don't remember"),
            L.T("welcome.dontRememberNote", "Privacy mode: nothing is kept after you close it, no covers, no recent list."));
        void Pick(bool value)
        {
            remember = value;
            Mark(yes, value);
            Mark(no, !value);
            go.IsEnabled = skip.IsEnabled = true;
        }
        yes.MouseLeftButtonUp += (_, _) => Pick(true);
        no.MouseLeftButtonUp += (_, _) => Pick(false);
        w.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is System.Windows.Input.Key.D1 or System.Windows.Input.Key.NumPad1 or System.Windows.Input.Key.Left) { Pick(true); e.Handled = true; }
            else if (e.Key is System.Windows.Input.Key.D2 or System.Windows.Input.Key.NumPad2 or System.Windows.Input.Key.Right) { Pick(false); e.Handled = true; }
        };
        var both = UniformGrid2(yes, no);
        page.Children.Add(both);
        page.Children.Add(Ui.Note(L.T("welcome.changeLater", "You can change this later in Preferences › General. B hides the player at once in either mode."), top: 6));

        bool tour = false;
        go = Ui.Btn(L.T("welcome.tour", "Show me around (1 minute)"), () => { tour = true; w.Close(); });
        skip = Ui.Btn(L.T("welcome.skip", "Skip the guide"), () => w.Close());
        go.IsEnabled = skip.IsEnabled = false;
        go.IsDefault = true;
        page.Children.Add(Ui.Buttons(skip, go));
        w.Content = page;
        w.ShowDialog();

        // Closed with the X before choosing: Privacy mode, as before this question existed.
        var personal = remember == true;
        s.AlwaysPersonal = personal;
        if (personal) s.Resume = true; // KeepRecent, InsightThumbnails and TitleShowsName are on by default
        s.Welcomed = true;
        s.ModesExplained = true; // the welcome replaces the older one-time note
        s.Save();
        Modes.SetPrivate(!personal);
        return tour && remember != null;
    }

    static Border Choice(string title, string note)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("TextBrush") });
        text.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Foreground = Ui.MutedBrush, Margin = new Thickness(0, 3, 0, 0) });
        return new Border
        {
            Child = text, Cursor = System.Windows.Input.Cursors.Hand, CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10, 12, 10), BorderThickness = new Thickness(1.5),
            Background = Ui.Res("CardBrush"), BorderBrush = Ui.Res("BorderBrush"),
        };
    }

    static void Mark(Border b, bool on)
    {
        b.BorderBrush = Ui.Res(on ? "AccentBrush" : "BorderBrush");
        b.Background = Ui.Res(on ? "AccentSoftBrush" : "CardBrush");
    }

    /// <summary>Two equal columns with a gap.</summary>
    static Grid UniformGrid2(UIElement left, UIElement right)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }
}
