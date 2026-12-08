namespace HandyLocalChromeTranslatorBridge.Core;

public sealed record BridgePaths(
    string DataDirectory,
    string ConfigPath,
    string SecretPath,
    string LogDirectory,
    string SupportBundleDirectory,
    string NativeDiscoveryPath)
{
    public string ProductReadinessPath => Path.Combine(DataDirectory, "product-readiness.json");
    public string HandyTransactionReceiptPath => Path.Combine(DataDirectory, "handy-transaction.json");
    public string AcceptanceDirectory => Path.Combine(DataDirectory, "acceptance");
    public string CandidateFreezePath => Path.Combine(DataDirectory, "candidate-freeze.json");
}

public static class Paths
{
    public static BridgePaths GetDefault()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var root = Path.Combine(appData, "HandyDualTranslatorBridge");
        return FromDataDirectory(root);
    }

    public static BridgePaths FromDataDirectory(string dataDirectory)
    {
        var root = Path.GetFullPath(dataDirectory);
        return new BridgePaths(
            root,
            Path.Combine(root, "config.json"),
            Path.Combine(root, "secret.dpapi"),
            Path.Combine(root, "logs"),
            Path.Combine(root, "support-bundles"),
            Path.Combine(root, "native-session.json"));
    }
}
