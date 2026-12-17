using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Everywhere.Modding.Abstractions;
using Everywhere.Views;
using Microsoft.Extensions.DependencyInjection;
using MonoMod.RuntimeDetour;
using Tabler.Avalonia;

namespace Makitoid.ChatMinimize;

/// <summary>Adds a taskbar minimize button to the Windows floating chat window.</summary>
public sealed class ChatMinimizeMod : IMod, IAsyncDisposable
{
    private IModContext? _context;
    private ChatWindow? _window;
    private StackPanel? _buttons;
    private Button? _button;
    private Hook? _lostFocusHook;
    private bool _wasShownInTaskbar;
    private bool _isMinimizing;

    /// <inheritdoc />
    public async ValueTask InitializeAsync(IModContext context, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return;

        _context = context;
        await Dispatcher.UIThread.InvokeAsync(
            () => Attach(context.Services.GetRequiredService<ChatWindow>()),
            DispatcherPriority.Normal,
            cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_context is not { } context) return;
        _context = null;

        // Do not wait on the UI dispatcher during process shutdown.
        if (context.StopReason != ModStopReason.Exit)
        {
            await Dispatcher.UIThread.InvokeAsync(Detach);
        }
        else
        {
            _lostFocusHook?.Dispose();
            _lostFocusHook = null;
        }
    }

    private void Attach(ChatWindow window)
    {
        if (window.TitleBarContent is not Border { Child: DockPanel dock })
            throw new InvalidOperationException("The floating chat title bar could not be found.");

        var buttons = dock.Children.OfType<StackPanel>().FirstOrDefault(panel =>
            DockPanel.GetDock(panel) == Dock.Right && panel.Children.OfType<Button>().Any(IsCloseButton));
        if (buttons is null || buttons.Children.OfType<Button>().FirstOrDefault(IsCloseButton) is not { } close)
            throw new InvalidOperationException("The floating chat close button could not be found.");

        var lostFocus = typeof(ChatWindow).GetMethod(
            "OnLostFocus", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
            binder: null, types: [typeof(FocusChangedEventArgs)], modifiers: null)
            ?? throw new MissingMethodException(typeof(ChatWindow).FullName, "OnLostFocus");

        var label = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh"
            ? "最小化到任务栏"
            : "Minimize to taskbar";
        var button = new Button
        {
            Name = "MakitoidMinimizeToTaskbar",
            Focusable = false,
            Content = new TablerIcon
            {
                Kind = TablerIconKind.Minus,
                Size = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        button.Classes.Add("TitleBar");
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);

        // Copy the close button's hit-testing role so this remains clickable inside the drag region.
        var elementRole = AvaloniaPropertyRegistry.Instance.GetRegisteredAttached(typeof(Button))
            .FirstOrDefault(property => property.Name == "ElementRole" && property.OwnerType.Name == "WindowDecorationProperties")
            ?? throw new InvalidOperationException("The title bar hit-testing role could not be found.");
        button.SetValue(elementRole, close.GetValue(elementRole));

        _window = window;
        _buttons = buttons;
        _button = button;
        _wasShownInTaskbar = window.ShowInTaskbar;
        _lostFocusHook = new Hook(lostFocus,
            (Action<Action<ChatWindow, FocusChangedEventArgs>, ChatWindow, FocusChangedEventArgs>)HandleLostFocus);
        button.Click += OnMinimizeClick;
        buttons.Children.Insert(buttons.Children.IndexOf(close), button);
    }

    private static bool IsCloseButton(Button button) => button.Classes.Contains("Close");

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        if (_window is not { } window || _context?.Stopping.IsCancellationRequested != false) return;

        _isMinimizing = true;
        try
        {
            window.SetCurrentValue(Window.ShowInTaskbarProperty, true);
            window.SetCurrentValue(Window.WindowStateProperty, WindowState.Minimized);
        }
        finally
        {
            _isMinimizing = false;
        }
    }

    private void HandleLostFocus(Action<ChatWindow, FocusChangedEventArgs> original, ChatWindow window, FocusChangedEventArgs e)
    {
        // The unpinned chat normally hides itself on focus loss, removing its taskbar entry.
        if (ReferenceEquals(window, _window) && (_isMinimizing || window.WindowState == WindowState.Minimized)) return;
        original(window, e);
    }

    private void Detach()
    {
        if (_button is { } button)
        {
            button.Click -= OnMinimizeClick;
            _buttons?.Children.Remove(button);
        }

        _lostFocusHook?.Dispose();
        _lostFocusHook = null;
        if (_window is { } window && window.ShowInTaskbar != _wasShownInTaskbar)
        {
            // If the taskbar entry was originally disabled, retain access to the window on unload.
            if (window.WindowState == WindowState.Minimized)
                window.SetCurrentValue(Window.WindowStateProperty, WindowState.Normal);
            window.SetCurrentValue(Window.ShowInTaskbarProperty, _wasShownInTaskbar);
        }

        _window = null;
        _buttons = null;
        _button = null;
    }
}