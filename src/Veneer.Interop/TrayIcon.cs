using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Veneer.Interop;

/// <summary>
/// Veneer's icon in the notification area: the executable's own icon until <see cref="SetIcon"/> replaces it. Only visible while the Windows taskbar
/// is (Veneer hides it): the same menu is also in the bar. Feed the owner window's messages to <see cref="WndProc"/>,
/// and call <see cref="OnShellRestarted"/> on <c>TaskbarCreated</c>: Explorer forgets every icon when it restarts.
/// </summary>
public sealed unsafe class TrayIcon : IDisposable
{
    const uint CallbackMessage = 0x8000 + 0x56; // WM_APP + 'V'
    const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, NIN_BALLOONUSERCLICK = 0x0400 + 5;
    static readonly Guid Id = new("5C0F6E37-0C0B-4B4C-9E2E-56454E454552"); // stable per app, so Windows keeps the user's "show/hide" choice

    readonly HWND owner;
    HICON icon;
    readonly string tip;
    bool added;
    bool useGuid = true;

    public TrayIcon(nint ownerWindow, string tooltip)
    {
        owner = (HWND)ownerWindow;
        tip = tooltip;
        HICON small;
        fixed (char* exe = Environment.ProcessPath ?? "")
            PInvoke.ExtractIconEx(exe, 0, null, &small, 1);
        icon = small;
        Add();
    }

    /// <summary>Left or right click on the icon: the app shows its menu at the mouse.</summary>
    public event Action? Clicked;

    /// <summary>The user clicked the last notice shown with <see cref="Notify"/>.</summary>
    public event Action? NoticeClicked;

    /// <summary>
    /// A notice from the icon. Windows shows it as a notification, and keeps it quiet during the user's quiet hours
    /// and focus time.
    /// </summary>
    public void Notify(string title, string text)
    {
        if (!added)
            return;
        var data = Data();
        data.uFlags |= NOTIFY_ICON_DATA_FLAGS.NIF_INFO;
        data.szInfoTitle = title.Length > 63 ? title[..63] : title;
        data.szInfo = text.Length > 255 ? text[..255] : text;
        data.dwInfoFlags = NOTIFY_ICON_INFOTIP_FLAGS.NIIF_INFO | NOTIFY_ICON_INFOTIP_FLAGS.NIIF_RESPECT_QUIET_TIME;
        if (!PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, &data))
            Veneer.Core.Log.Write("tray: the notice could not be shown");
    }

    /// <summary>The icon size the notification area wants now, in physical pixels (16 at 100%, 20 at 125%, ...).</summary>
    public int IconSize => PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXSMICON, PInvoke.GetDpiForWindow(owner));

    /// <summary>Shows <paramref name="png"/> (a PNG of <paramref name="px"/> square pixels) as the icon from now on.</summary>
    public void SetIcon(byte[] png, int px)
    {
        HICON made;
        fixed (byte* bits = png)
            made = PInvoke.CreateIconFromResourceEx(bits, (uint)png.Length, true, 0x00030000, px, px, IMAGE_FLAGS.LR_DEFAULTCOLOR);
        if (made.IsNull)
        {
            Veneer.Core.Log.Write("tray: the new icon could not be made");
            return;
        }

        var old = icon;
        icon = made;
        if (added)
        {
            var data = Data();
            data.uFlags |= NOTIFY_ICON_DATA_FLAGS.NIF_ICON;
            data.hIcon = icon;
            Veneer.Core.Log.Write(PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, &data)
                ? $"tray: icon updated ({px} px)" : "tray: the icon could not be updated");
        }

        if (!old.IsNull)
            PInvoke.DestroyIcon(old);
    }

    public void OnShellRestarted()
    {
        added = false;
        Add();
    }

    /// <summary>Call for every message of the owner window. Returns true when the message was the icon's.</summary>
    public bool WndProc(int msg, nint lParam)
    {
        if (msg != CallbackMessage)
            return false;
        if ((int)lParam is WM_LBUTTONUP or WM_RBUTTONUP)
        {
            // The owner must be in front, or the menu would not close when the user clicks elsewhere.
            PInvoke.SetForegroundWindow(owner);
            Clicked?.Invoke();
        }
        else if ((int)lParam == NIN_BALLOONUSERCLICK)
        {
            NoticeClicked?.Invoke();
        }

        return true;
    }

    void Add()
    {
        useGuid = true;
        added = TryAdd();
        if (!added)
        {
            // Left over from a previous run that died: take it over.
            var stale = Data();
            PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, &stale);
            added = TryAdd();
        }

        if (!added)
        {
            // Windows ties the GUID to the executable's path: another copy of Veneer (a Debug build, an older
            // install) owns it. Fall back to the classic window + number identity.
            useGuid = false;
            added = TryAdd();
        }

        if (!added)
            Veneer.Core.Log.Write("tray: the notification-area icon could not be added");
    }

    bool TryAdd()
    {
        var data = Data();
        data.uFlags |= NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP;
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = icon;
        data.szTip = tip;
        return PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, &data);
    }

    NOTIFYICONDATAW Data() => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW),
        hWnd = owner,
        uID = 1,
        guidItem = useGuid ? Id : default,
        uFlags = useGuid ? NOTIFY_ICON_DATA_FLAGS.NIF_GUID : 0,
    };

    public void Dispose()
    {
        if (added)
        {
            var data = Data();
            PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, &data);
            added = false;
        }

        if (!icon.IsNull)
            PInvoke.DestroyIcon(icon);
    }
}
