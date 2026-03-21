namespace TrackDeck.Interop;

public sealed class NotificationService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;

    public NotificationService()
    {
        _notifyIcon = new NotifyIcon
        {
            Visible = true,
            Icon = SystemIcons.Application
        };
    }

    public void AttachMenu(ContextMenuStrip menu)
    {
        _notifyIcon.ContextMenuStrip = menu;
    }

    public void SetTooltip(string text)
    {
        _notifyIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    public void ShowInfo(string title, string text)
    {
        _notifyIcon.ShowBalloonTip(2000, title, text, ToolTipIcon.Info);
    }

    public void ShowError(string title, string text)
    {
        _notifyIcon.ShowBalloonTip(3000, title, text, ToolTipIcon.Error);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
