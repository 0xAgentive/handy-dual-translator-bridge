using HandyLocalChromeTranslatorBridge.Acceptance;

namespace HandyLocalChromeTranslatorBridge.InsertionProbe;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (!TryReadArgument(args, "--session", out var sessionText) ||
            !Guid.TryParse(sessionText, out var sessionId) || sessionId == Guid.Empty ||
            !TryReadArgument(args, "--pipe", out var pipeName) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(AcceptanceProtocol.ProbeTokenEnvironmentVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(AcceptanceProtocol.FingerprintKeyEnvironmentVariable)))
        {
            MessageBox.Show(
                "Insertion Probe запускается только из Owner Acceptance Wizard.",
                "Handy Insertion Probe",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 2;
        }

        using var mutex = new Mutex(
            initiallyOwned: true,
            $"Local\\HandyDualTranslatorInsertionProbe.{sessionId:N}",
            out var created);
        if (!created)
        {
            return 3;
        }

        var token = Environment.GetEnvironmentVariable(AcceptanceProtocol.ProbeTokenEnvironmentVariable)!;
        var fingerprintKey = Environment.GetEnvironmentVariable(AcceptanceProtocol.FingerprintKeyEnvironmentVariable)!;
        Environment.SetEnvironmentVariable(AcceptanceProtocol.ProbeTokenEnvironmentVariable, null);
        Environment.SetEnvironmentVariable(AcceptanceProtocol.FingerprintKeyEnvironmentVariable, null);
        var client = new AcceptancePipeClient(sessionId, pipeName, token);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            client.ConnectAsync(timeout.Token).GetAwaiter().GetResult();
            using var form = new ProbeForm(sessionId, client, fingerprintKey);
            Application.Run(form);
            return 0;
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                $"Acceptance IPC недоступен: {exception.GetType().Name}",
                "Handy Insertion Probe",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 4;
        }
        finally
        {
            client.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static bool TryReadArgument(string[] args, string name, out string value)
    {
        for (var index = 0; index + 1 < args.Length; index++)
        {
            if (string.Equals(args[index], name, StringComparison.Ordinal))
            {
                value = args[index + 1];
                return !string.IsNullOrWhiteSpace(value);
            }
        }
        value = string.Empty;
        return false;
    }
}
