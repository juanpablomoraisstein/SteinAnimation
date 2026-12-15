using System.Drawing;
using System.IO;
using System.Windows;
using SteinAnimation.Engine;
using Forms = System.Windows.Forms;

namespace SteinAnimation.App.Services;

/// <summary>Notification-area icon with a small menu. Every item performs a real action.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly AppController _controller;
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _pauseItem;
    private readonly Forms.ToolStripMenuItem _dockItem;
    private readonly Forms.ToolStripMenuItem _startupItem;
    private readonly Icon _appIcon;

    public TrayIcon(AppController controller, Action openWindow, Action exit)
    {
        _controller = controller;
        _appIcon = LoadIcon();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Abrir Stein Animation", null, (_, _) => openWindow());
        menu.Items.Add(new Forms.ToolStripSeparator());
        _pauseItem = new Forms.ToolStripMenuItem("Pausar efeito Genie", null, (_, _) => controller.SetPaused(controller.Settings.Enabled));
        menu.Items.Add(_pauseItem);
        _dockItem = new Forms.ToolStripMenuItem("Dock Magnification", null, (_, _) => controller.SetDockEnabled(!controller.Settings.Dock.Enabled));
        menu.Items.Add(_dockItem);
        _startupItem = new Forms.ToolStripMenuItem("Iniciar com o Windows", null, (_, _) => controller.SetStartWithWindows(!controller.IsStartWithWindowsEnabled));
        menu.Items.Add(_startupItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => exit());
        menu.Opening += (_, _) => Refresh();

        _icon = new Forms.NotifyIcon
        {
            Icon = _appIcon,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                openWindow();
            }
        };

        controller.SettingsChanged += (_, _) => Refresh();
        controller.Engine.StatusChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(Refresh);
        Refresh();
    }

    /// <summary>Shows a non-blocking notification next to the tray icon.</summary>
    public void ShowHint(string title, string text) => _icon.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _appIcon.Dispose();
    }

    private void Refresh()
    {
        var paused = !_controller.Settings.Enabled;
        _pauseItem.Text = paused ? "Retomar efeito Genie" : "Pausar efeito Genie";
        _dockItem.Checked = _controller.Settings.Dock.Enabled;
        _startupItem.Checked = _controller.IsStartWithWindowsEnabled;
        var status = _controller.Engine.Status switch
        {
            EngineStatus.Running => "ativo",
            EngineStatus.Paused => "pausado",
            EngineStatus.PausedReducedMotion => "pausado (efeitos de animação do Windows desligados)",
            EngineStatus.Faulted => "erro",
            _ => "parado",
        };
        var text = $"Stein Animation — Dock {(_controller.Settings.Dock.Enabled ? "ativo" : "desligado")} · Genie {status}";
        _icon.Text = text.Length > 63 ? text[..63] : text;
    }

    private static Icon LoadIcon()
    {
        var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/SteinAnimation.ico"));
        if (info is null)
        {
            return (Icon)SystemIcons.Application.Clone();
        }

        using Stream stream = info.Stream;
        return new Icon(stream, Forms.SystemInformation.SmallIconSize);
    }
}
