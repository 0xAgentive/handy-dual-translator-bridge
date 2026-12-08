using System.Runtime.InteropServices;

namespace HandyLocalChromeTranslatorBridge.App;

internal static class ClipboardSecretLease
{
    private static readonly List<System.Windows.Forms.Timer> Timers = [];

    public static void CopyWithWarning(IWin32Window? owner, string secret)
    {
        if (MessageBox.Show(
                owner,
                "API key является локальным секретом. Он будет помещён в clipboard только для настройки Handy и автоматически очищен через 2 минуты, если clipboard не изменится. Продолжить?",
                "Копирование локального секрета",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }

        Clipboard.SetText(secret);
        var timer = new System.Windows.Forms.Timer { Interval = 120_000 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                if (Clipboard.ContainsText() && string.Equals(Clipboard.GetText(), secret, StringComparison.Ordinal))
                {
                    Clipboard.Clear();
                }
            }
            catch (ExternalException)
            {
                // Another process owns the clipboard. Never overwrite newer clipboard content.
            }
            finally
            {
                timer.Dispose();
                Timers.Remove(timer);
            }
        };
        Timers.Add(timer);
        timer.Start();
    }
}
