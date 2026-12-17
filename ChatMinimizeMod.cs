using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Everywhere.Modding.Abstractions;
using Everywhere.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MonoMod.RuntimeDetour;
using Tabler.Avalonia;

namespace Makitoid.ChatMinimize;

/// <summary>Adds a taskbar minimize button to the Windows floating chat window.</summary>
public sealed class ChatMinimizeMod : IMod, IAsyncDisposable
{
    private IModContext? _context;
    private Window? _window;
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
            () => AttachIfCompatible(context.Services),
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

    private void AttachIfCompatible(IServiceProvider services)
    {
        try
        {
            Attach(services);
        }
        catch (Exception exception) when (exception is TypeLoadException or MissingMemberException or
            FileNotFoundException or FileLoadException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            Detach();
            services.GetService<ILoggerFactory>()?.CreateLogger("Makitoid.ChatMinimize").LogWarning(
                exception, "Chat Minimize is inactive because this host's floating chat UI could not be extended safely.");
        }
    }

    // Keep calls into version-sensitive host types out of the compatibility wrapper's JIT body.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Attach(IServiceProvider services)
    {
        var window = services.GetRequiredService<ChatWindow>();
        if (window.TitleBarContent is not Control titleBar)
            throw new InvalidOperationException("The floating chat title bar could not be found.");

        var rows = titleBar.GetLogicalDescendants().Prepend(titleBar).OfType<StackPanel>()
            .Where(panel => panel.Orientation == Orientation.Horizontal)
            .SelectMany(panel => panel.Children.OfType<Button>().Select(button => (Panel: panel, Button: button)))
            .ToArray();
        var matches = rows.Where(pair => pair.Button.Classes.Contains("Close")).ToArray();
        if (matches.Length == 0)
            matches = rows.Where(pair => pair.Button.Content is TablerIcon { Kind: TablerIconKind.X }).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("A unique floating chat close button could not be found.");

        var (buttons, close) = matches[0];
        if (buttons.Children.OfType<Button>().Any(IsMinimizeButton)) return;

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

    private static bool IsMinimizeButton(Button button) =>
        button.Name?.Contains("Minimize", StringComparison.OrdinalIgnoreCase) == true ||
        button.Content is TablerIcon { Kind: TablerIconKind.Minus };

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