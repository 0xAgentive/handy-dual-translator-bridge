namespace HandyLocalChromeTranslatorBridge.Core;

public sealed record LegacyDataMigrationResult(
    string Status,
    string LegacyDirectory,
    string CurrentDirectory,
    bool ConfigCopied,
    bool SecretCopied);

public static class LegacyDataMigration
{
    public static string LegacyDefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LocalChromeTranslatorBridge");

    public static LegacyDataMigrationResult CopyDefaultIfNeeded(BridgePaths current) =>
        CopyIfNeeded(LegacyDefaultDirectory, current);

    public static LegacyDataMigrationResult CopyIfNeeded(string legacyDirectory, BridgePaths current)
    {
        var legacyRoot = Path.GetFullPath(legacyDirectory);
        var currentRoot = Path.GetFullPath(current.DataDirectory);
        if (PathEquals(legacyRoot, currentRoot))
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Legacy and current data directories must differ.");
        }

        var legacyConfig = Path.Combine(legacyRoot, "config.json");
        var legacySecret = Path.Combine(legacyRoot, "secret.dpapi");
        var currentConfigExists = File.Exists(current.ConfigPath);
        var currentSecretExists = File.Exists(current.SecretPath);
        if (currentConfigExists || currentSecretExists)
        {
            if (currentConfigExists != currentSecretExists)
            {
                throw new BridgeException("CONFIGURATION_INVALID", "Current bridge config and secret are incomplete; legacy data was not mixed in.");
            }
            return new LegacyDataMigrationResult("current_present", legacyRoot, currentRoot, false, false);
        }

        var legacyConfigExists = File.Exists(legacyConfig);
        var legacySecretExists = File.Exists(legacySecret);
        if (!legacyConfigExists && !legacySecretExists)
        {
            return new LegacyDataMigrationResult("legacy_absent", legacyRoot, currentRoot, false, false);
        }
        if (!legacyConfigExists || !legacySecretExists)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Legacy bridge config and secret are incomplete; automatic migration was refused.");
        }

        RejectReparsePoint(legacyRoot);
        RejectReparsePoint(legacyConfig);
        RejectReparsePoint(legacySecret);
        Directory.CreateDirectory(currentRoot);
        RejectReparsePoint(currentRoot);
        var configCopied = false;
        var secretCopied = false;
        try
        {
            CopyNew(legacyConfig, current.ConfigPath);
            configCopied = true;
            CopyNew(legacySecret, current.SecretPath);
            secretCopied = true;
            return new LegacyDataMigrationResult("copied", legacyRoot, currentRoot, true, true);
        }
        catch
        {
            if (secretCopied && File.Exists(current.SecretPath))
            {
                File.Delete(current.SecretPath);
            }
            if (configCopied && File.Exists(current.ConfigPath))
            {
                File.Delete(current.ConfigPath);
            }
            throw;
        }
    }

    private static void CopyNew(string source, string destination)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
        input.CopyTo(output);
        output.Flush(flushToDisk: true);
        ProductReadinessTracker.RestrictToCurrentUser(destination);
    }

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new BridgeException("CONFIGURATION_INVALID", "Legacy data migration refuses reparse points.");
        }
    }

    private static bool PathEquals(string left, string right) => string.Equals(
        Path.GetFullPath(left),
        Path.GetFullPath(right),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
