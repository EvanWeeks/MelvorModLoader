using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace Alerts;

/// <summary>
/// The desktop's own notification, on whatever system the game runs on:
/// Linux (and Steam Deck): the freedesktop notification service over D-Bus. KDE Plasma, GNOME, XFCE, Cinnamon, dunst, mako,
///   swaync... all implement it, so no desktop needs to be detected; each shows the alert in its own style.
/// Windows (and Proton): a notification-area balloon, which Windows 10 and 11 show as a toast with the system sound.
/// </summary>
public interface ISystemNotifier
{
    /// <summary>What is used, for the window and the log: "KDE Plasma 6.8.4 notifications".</summary>
    string Description { get; }
    /// <summary>Shows a notification. Never throws and never blocks the frame; failures go to the log.</summary>
    void Show(string title, string body);
    void Dispose();
}

public static class Notifiers
{
    public static ISystemNotifier Create(Action<string> log)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return new WindowsNotifier(log);
            if (OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD()) return new FreedesktopNotifier(log);
        }
        catch (Exception e) { log("The desktop notifications could not be set up: " + e.Message); }
        return new NoNotifier();
    }
}

sealed class NoNotifier : ISystemNotifier
{
    public string Description => "not available on this system";
    public void Show(string title, string body) { }
    public void Dispose() { }
}

/// <summary>org.freedesktop.Notifications on the session bus (the Desktop Notifications Specification).</summary>
sealed class FreedesktopNotifier : ISystemNotifier
{
    const string Service = "org.freedesktop.Notifications", ObjectPath = "/org/freedesktop/Notifications";
    const uint SteamAppId = 3218350;

    readonly Action<string> _log;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly Task _ready;
    Tmds.DBus.Protocol.DBusConnection? _bus;
    bool _sound;
    string _icon = "dialog-information";

    public string Description { get; private set; } = "desktop notifications (connecting...)";

    public FreedesktopNotifier(Action<string> log)
    {
        _log = log;
        _ready = Task.Run(ConnectAsync);
    }

    async Task ConnectAsync()
    {
        try
        {
            string? address = Tmds.DBus.Protocol.DBusAddress.Session;
            if (string.IsNullOrEmpty(address)) throw new InvalidOperationException("there is no D-Bus session (DBUS_SESSION_BUS_ADDRESS is not set)");
            var bus = new Tmds.DBus.Protocol.DBusConnection(address);
            await bus.ConnectAsync();
            (string name, string vendor, string version) = await bus.CallMethodAsync(Call(bus, "GetServerInformation", null),
                (m, _) => { var r = m.GetBodyReader(); return (r.ReadString(), r.ReadString(), r.ReadString()); });
            string[] caps = await bus.CallMethodAsync(Call(bus, "GetCapabilities", null), (m, _) => m.GetBodyReader().ReadArrayOfString());
            _sound = caps.Contains("sound");
            _icon = FindSteamIcon() ?? "dialog-information";
            _bus = bus;
            string who = name == "Plasma" ? "KDE Plasma" : name;
            Description = $"{who} {version} notifications";
            _log($"Desktop notifications: {who} {version} ({vendor}), sound {(_sound ? "by the desktop" : "by canberra-gtk-play when there")}, icon {_icon}");
        }
        catch (Exception e)
        {
            Description = "desktop notifications not reachable";
            _log("Desktop notifications are not reachable, only the in-game banner will show: " + e.Message);
        }
    }

    /// <summary>Steam puts each game's icon into the icon theme as steam_icon_&lt;app id&gt;.</summary>
    static string? FindSteamIcon()
    {
        string name = "steam_icon_" + SteamAppId;
        string? data = System.Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrEmpty(data)) data = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), ".local", "share");
        string hicolor = Path.Combine(data, "icons", "hicolor");
        try { return Directory.Exists(hicolor) && Directory.EnumerateFiles(hicolor, name + ".png", SearchOption.AllDirectories).Any() ? name : null; }
        catch { return null; }
    }

    static Tmds.DBus.Protocol.MessageBuffer Call(Tmds.DBus.Protocol.DBusConnection bus, string member, string? signature)
    {
        using var w = bus.GetMessageWriter();
        w.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: Service, member: member, signature: signature);
        return w.CreateMessage();
    }

    public void Show(string title, string body) => _ = ShowAsync(title, body);

    async Task ShowAsync(string title, string body)
    {
        try
        {
            await _ready;
            if (_bus is not { } bus) return;
            await _gate.WaitAsync();
            try
            {
                Tmds.DBus.Protocol.MessageBuffer message;
                using (var w = bus.GetMessageWriter())
                {
                    // Notify(app_name s, replaces_id u, app_icon s, summary s, body s, actions as, hints a{sv}, expire_timeout i)
                    w.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: Service, member: "Notify", signature: "susssasa{sv}i");
                    w.WriteString("Melvor Idle 2");
                    w.WriteUInt32(0);
                    w.WriteString(_icon);
                    w.WriteString(title);
                    w.WriteString(Markup(body));
                    w.WriteArray(Array.Empty<string>());
                    var hints = w.WriteDictionaryStart();
                    w.WriteDictionaryEntryStart(); w.WriteString("sound-name"); w.WriteVariantString("complete");
                    w.WriteDictionaryEntryStart(); w.WriteString("urgency"); w.WriteVariantByte(1);
                    w.WriteDictionaryEnd(hints);
                    w.WriteInt32(-1);   // the desktop's own time on screen
                    message = w.CreateMessage();
                }
                await bus.CallMethodAsync(message, (m, _) => m.GetBodyReader().ReadUInt32());
            }
            finally { _gate.Release(); }
            if (!_sound) PlaySound();
        }
        catch (Exception e) { _log("A desktop notification failed: " + e.Message); }
    }

    /// <summary>Servers that show "body-markup" read &lt; and &amp; as markup; item names never hold them, but be safe.</summary>
    static string Markup(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>For servers without the "sound" capability: the freedesktop "complete" sound, when canberra-gtk-play is there.</summary>
    static void PlaySound()
    {
        try
        {
            var start = new ProcessStartInfo("canberra-gtk-play") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            start.ArgumentList.Add("-i");
            start.ArgumentList.Add("complete");
            start.ArgumentList.Add("-d");
            start.ArgumentList.Add("Melvor Idle 2");
            // Steam's overlay library is preloaded into the game; a host program does not want it.
            start.Environment.Remove("LD_PRELOAD");
            Process.Start(start)?.Dispose();
        }
        catch { }   // not installed: the notification still shows
    }

    public void Dispose()
    {
        try { _bus?.Dispose(); } catch { }
    }
}

/// <summary>
/// Shell_NotifyIcon with a balloon: Windows 10 and 11 show it as a toast (with the system's notification sound) and keep it
/// in the notification centre. Needs no package and no app registration. The icon is removed again when the game closes.
/// </summary>
sealed class WindowsNotifier : ISystemNotifier
{
    const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    const int NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_INFO = 0x10;
    const int NIIF_USER = 0x4, NIIF_LARGE_ICON = 0x20, NIIF_INFO = 0x1;
    const int NOTIFYICON_VERSION_4 = 4;
    const int IconId = 0x4D4D4C;   // "MML"

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATAW
    {
        public int cbSize;
        public nint hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;   // union with uTimeout
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(int message, ref NOTIFYICONDATAW data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern nint ExtractIconW(nint instance, string file, int index);
    [DllImport("user32.dll")] static extern nint LoadIconW(nint instance, nint name);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);

    readonly Action<string> _log;
    nint _hwnd, _icon;
    bool _added, _ownIcon;

    public string Description => "Windows notifications";

    public WindowsNotifier(Action<string> log)
    {
        _log = log;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Dispose();
    }

    NOTIFYICONDATAW Data(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(), hWnd = _hwnd, uID = IconId, uFlags = flags, hIcon = _icon,
        szTip = "Melvor Idle 2 alerts", szInfo = "", szInfoTitle = "",
    };

    bool EnsureIcon()
    {
        if (_added) return true;
        _hwnd = (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle);
        string? exe = System.Environment.ProcessPath;
        if (exe != null) { _icon = ExtractIconW(0, exe, 0); _ownIcon = _icon > 1; }
        if (!_ownIcon) _icon = LoadIconW(0, 32516);   // IDI_INFORMATION
        NOTIFYICONDATAW add = Data(NIF_ICON | NIF_TIP);
        if (!Shell_NotifyIconW(NIM_ADD, ref add))
        {
            _log("Windows did not take the notification icon (Shell_NotifyIcon failed).");
            return false;
        }
        add.uVersion = NOTIFYICON_VERSION_4;
        Shell_NotifyIconW(NIM_SETVERSION, ref add);
        _added = true;
        return true;
    }

    public void Show(string title, string body)
    {
        try
        {
            if (!EnsureIcon()) return;
            NOTIFYICONDATAW info = Data(NIF_INFO | NIF_ICON | NIF_TIP);
            info.szInfoTitle = Cut(title, 63);
            info.szInfo = Cut(body, 255);
            info.dwInfoFlags = _ownIcon ? NIIF_USER | NIIF_LARGE_ICON : NIIF_INFO;
            info.hBalloonIcon = _icon;
            if (!Shell_NotifyIconW(NIM_MODIFY, ref info)) _log("Windows did not show the notification (Shell_NotifyIcon failed).");
        }
        catch (Exception e) { _log("A Windows notification failed: " + e.Message); }
    }

    static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    public void Dispose()
    {
        try
        {
            if (_added) { NOTIFYICONDATAW del = Data(0); Shell_NotifyIconW(NIM_DELETE, ref del); _added = false; }
            if (_ownIcon && _icon != 0) { DestroyIcon(_icon); _icon = 0; }
        }
        catch { }
    }
}
