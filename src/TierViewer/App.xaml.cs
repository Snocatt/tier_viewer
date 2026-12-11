using System.Windows;

namespace TierViewer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Every window (main, detached playlist, dialogs) gets the dark title bar and the app icon.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) =>
            {
                var w = (Window)s;
                Theme.UseDarkTitleBar(w);
                if (w.Icon == null && MainWindow?.Icon is { } icon) w.Icon = icon;
            }));
        // Korean (and other) IMEs swallow letter keys as "ImeProcessed" and turn right Ctrl into a Hanja key.
        // Turn the IME off everywhere except text boxes, so hotkeys work without switching input language.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => System.Windows.Input.InputMethod.SetIsInputMethodEnabled((Window)s, false)));
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Primitives.TextBoxBase), UIElement.PreviewGotKeyboardFocusEvent,
            new System.Windows.Input.KeyboardFocusChangedEventHandler((s, _) => System.Windows.Input.InputMethod.SetIsInputMethodEnabled((DependencyObject)s, true)));
        base.OnStartup(e);
    }
}
