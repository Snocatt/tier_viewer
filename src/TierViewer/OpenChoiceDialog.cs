using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TierViewer;

public enum OpenChoice { Cancel, Add, New }

/// <summary>
/// Files or folders are opened while a list is already open: add them to it, or open them as a new list.
/// Left-hand keys: A / 1 / Enter = add, S / 2 = new list, D = remember the choice, Esc = cancel.
/// </summary>
public sealed class OpenChoiceDialog : Window
{
    OpenChoice _choice = OpenChoice.Cancel;
    readonly CheckBox _remember = new() { Content = L.T("openchoicedialog.Remember my choice (D) - change it in Preference", "Remember my choice (D)  - change it in Preferences, Library") };

    OpenChoiceDialog(IReadOnlyList<string> paths)
    {
        Title = AppInfo.Name;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Ui.Dress(this);

        // Privacy: the dialog names what is being opened only in personal mode.
        var what = paths.Count == 1 && !Modes.Private ? $"\"{Path.GetFileName(paths[0].TrimEnd('\\', '/'))}\""
                 : paths.Count == 1 ? (Directory.Exists(paths[0]) ? L.T("openchoicedialog.this folder", "this folder") : L.T("openchoicedialog.this file", "this file"))
                 : L.F("openchoicedialog.these {} items", "these {0} items", paths.Count);
        var add = Ui.Btn(L.T("openchoicedialog.Add to current list (A)", "Add to current list  (A)"), () => Close(OpenChoice.Add));
        add.IsDefault = true;
        var fresh = Ui.Btn(L.T("openchoicedialog.Open as new list (S)", "Open as new list  (S)"), () => Close(OpenChoice.New));
        var cancel = Ui.Btn(L.T("openchoicedialog.Cancel", "Cancel"), () => Close(OpenChoice.Cancel));
        cancel.IsCancel = true;

        var panel = new StackPanel { Margin = new Thickness(18, 10, 18, 16), MaxWidth = 520 };
        panel.Children.Add(Ui.Heading(L.F("openchoicedialog.Open {}", "Open {0}", what), top: 0));
        panel.Children.Add(Ui.Note(L.T("openchoicedialog.A list is already open. Add to it, or open as a", "A list is already open. Add to it, or open as a new list? Enter = add.")));
        panel.Children.Add(Ui.Spaced(_remember));
        panel.Children.Add(Ui.Buttons(add, fresh, cancel));
        Content = panel;

        PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.A or Key.D1 or Key.NumPad1: Close(OpenChoice.Add); break;
                case Key.S or Key.D2 or Key.NumPad2: Close(OpenChoice.New); break;
                case Key.D: _remember.IsChecked = _remember.IsChecked != true; break;
                default: return;
            }
            e.Handled = true;
        };
        // Take the keyboard: else keys can still reach the video (mpv) window behind it.
        Loaded += (_, _) => { Activate(); add.Focus(); };
    }

    void Close(OpenChoice choice)
    {
        _choice = choice;
        Close();
    }

    public static OpenChoice Ask(Window owner, IReadOnlyList<string> paths)
    {
        var dialog = new OpenChoiceDialog(paths) { Owner = owner };
        dialog.ShowDialog();
        if (dialog._choice != OpenChoice.Cancel && dialog._remember.IsChecked == true)
        {
            Settings.Current.OpenWhileLoaded = dialog._choice == OpenChoice.Add ? "add" : "new";
            Settings.Current.Save();
        }
        return dialog._choice;
    }
}
