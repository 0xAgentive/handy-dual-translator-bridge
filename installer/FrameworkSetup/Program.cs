using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Handy Dual Translator Setup")]
[assembly: AssemblyCompany("Local user install")]
[assembly: AssemblyProduct("Handy Dual Translator")]
[assembly: AssemblyVersion("0.5.0.2")]
[assembly: AssemblyFileVersion("0.5.0.2")]

namespace HandyDualTranslatorBridge.FrameworkSetup
{
    internal static class Program
    {
        private const string ProductName = "Handy Dual Translator";
        private const string ProductVersion = "0.5.0-rc.2";
        private const string ProductId = "handy-dual-translator-bridge";
        private const string AppExeName = "HandyLocalChromeTranslatorBridge.exe";
        private const string UninstallExeName = "HandyDualTranslatorBridge.Uninstall.exe";
        private const string NativeHostName = "com.handy_local_chrome_translator.bridge";
        private const string MarkerName = "hdt-install.marker";
        private const string RunValueName = "HandyDualTranslatorBridge";
        private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\HandyDualTranslatorBridge";
        private const string NativeHostKeyPath = @"Software\Microsoft\Edge\NativeMessagingHosts\com.handy_local_chrome_translator.bridge";
        private const int MoveFileDelayUntilReboot = 0x4;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existingFileName, string newFileName, int flags);

        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
#if UNINSTALL_ONLY
                return RunUninstaller(args);
#else
                return RunSetup(args);
#endif
            }
            catch (Exception exception)
            {
                MessageBox.Show(exception.Message, ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

#if !UNINSTALL_ONLY
        private static int RunSetup(string[] args)
        {
            if (args.Length == 2 && string.Equals(args[0], "--install-current-user", StringComparison.Ordinal))
            {
                InstallOrRepair(args[1], true);
                return 0;
            }
            if (args.Length == 3 &&
                string.Equals(args[0], "--install-current-user", StringComparison.Ordinal) &&
                string.Equals(args[2], "--no-startup", StringComparison.Ordinal))
            {
                InstallOrRepair(args[1], false);
                return 0;
            }
            if (args.Length != 0)
            {
                throw new InvalidOperationException("Допустимо: --install-current-user <каталог> [--no-startup].");
            }

            var defaultInstall = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HandyDualTranslatorBridge");
            using (var form = new SetupForm(defaultInstall))
            {
                if (form.ShowDialog() != DialogResult.OK)
                {
                    return 1;
                }
                if (form.SelectedOperation == SetupOperation.Uninstall)
                {
                    LaunchInstalledUninstaller(form.InstallDirectory);
                    return 0;
                }

                InstallOrRepair(form.InstallDirectory, form.EnableStartup);
                MessageBox.Show(
                    "Handy Dual Translator установлен и готов к первому запуску.\r\n\r\n" +
                    (form.EnableStartup ? "Автозапуск вместе с Windows включён.\r\n" : "Автозапуск выключен.\r\n") +
                    "Google Translate Web работает без расширения. Chromium Local подключается отдельно из папки extension.\r\n" +
                    "Настройки и файлы Handy не изменялись.",
                    ProductName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return 0;
            }
        }

        private static void InstallOrRepair(string requestedInstallDirectory, bool enableStartup)
        {
            var installDirectory = ValidateInstallDirectory(requestedInstallDirectory, allowMissing: true);
            var parent = Path.GetDirectoryName(installDirectory);
            if (string.IsNullOrEmpty(parent))
            {
                throw new InvalidOperationException("У каталога установки нет родительского каталога.");
            }
            Directory.CreateDirectory(parent);

            var existing = Directory.Exists(installDirectory);
            if (existing && Directory.EnumerateFileSystemEntries(installDirectory).Any() && !HasValidMarker(installDirectory))
            {
                throw new InvalidOperationException("Непустой каталог не принадлежит Handy Dual Translator Bridge.");
            }

            var suffix = Guid.NewGuid().ToString("N");
            var stage = Path.Combine(parent, ".HandyDualTranslatorBridge.stage." + suffix);
            var rollback = Path.Combine(parent, ".HandyDualTranslatorBridge.rollback." + suffix);
            var nativeBefore = RegistryValueSnapshot.Capture(Registry.CurrentUser, NativeHostKeyPath);
            var runBefore = RegistryValueSnapshot.Capture(
                Registry.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                RunValueName);
            var uninstallBefore = RegistryKeySnapshot.Capture(Registry.CurrentUser, UninstallKeyPath);
            var oldMoved = false;
            var newMoved = false;
            try
            {
                ExtractEmbeddedPayload(stage);
                ValidatePayload(stage);
                WriteMarker(stage);
                StopInstalledProcesses(installDirectory);

                if (existing)
                {
                    if (!Directory.EnumerateFileSystemEntries(installDirectory).Any())
                    {
                        Directory.Delete(installDirectory);
                    }
                    else
                    {
                        EnsureTreeHasNoReparsePoints(installDirectory);
                        Directory.Move(installDirectory, rollback);
                        oldMoved = true;
                    }
                }
                Directory.Move(stage, installDirectory);
                newMoved = true;

                var manifestPath = Path.Combine(installDirectory, NativeHostName + ".json");
                RewriteNativeManifest(manifestPath, installDirectory);
                SetRegistryDefault(NativeHostKeyPath, manifestPath);
                SetStartup(installDirectory, enableStartup);
                RegisterUninstall(installDirectory);
                StartBridge(installDirectory);

            }
            catch (Exception installFailure)
            {
                var rollbackFailures = new List<Exception>();
                try
                {
                    if (newMoved && Directory.Exists(installDirectory) && HasValidMarker(installDirectory))
                    {
                        TryStopInstalledProcesses(installDirectory);
                        DeleteTreeNoReparse(installDirectory);
                    }
                    if (oldMoved && Directory.Exists(rollback) && !Directory.Exists(installDirectory))
                    {
                        Directory.Move(rollback, installDirectory);
                        oldMoved = false;
                    }
                }
                catch (Exception rollbackFailure)
                {
                    rollbackFailures.Add(rollbackFailure);
                }
                foreach (var restore in new Action[] { nativeBefore.Restore, runBefore.Restore, uninstallBefore.Restore })
                {
                    try
                    {
                        restore();
                    }
                    catch (Exception restoreFailure)
                    {
                        rollbackFailures.Add(restoreFailure);
                    }
                }
                if (rollbackFailures.Count != 0)
                {
                    rollbackFailures.Insert(0, installFailure);
                    throw new AggregateException("Установка завершилась ошибкой, и откат был неполным.", rollbackFailures);
                }
                throw;
            }
            finally
            {
                if (Directory.Exists(stage))
                {
                    TryDeleteTreeNoReparse(stage);
                }
            }

            if (oldMoved && Directory.Exists(rollback))
            {
                TryDeleteTreeNoReparse(rollback);
            }
        }

        private static void ExtractEmbeddedPayload(string destination)
        {
            Directory.CreateDirectory(destination);
            var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip");
            if (resource == null)
            {
                throw new InvalidOperationException("В Setup отсутствует payload.zip.");
            }
            using (resource)
            using (var archive = new ZipArchive(resource, ZipArchiveMode.Read, false, Encoding.UTF8))
            {
                var root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                foreach (var entry in archive.Entries.OrderBy(item => item.FullName, StringComparer.Ordinal))
                {
                    if (string.IsNullOrEmpty(entry.FullName) ||
                        entry.FullName[0] == '/' ||
                        entry.FullName.IndexOf('\\') >= 0 ||
                        entry.FullName.IndexOf(':') >= 0)
                    {
                        throw new InvalidOperationException("Payload содержит недопустимое имя ZIP entry.");
                    }
                    var normalized = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    var target = Path.GetFullPath(Path.Combine(destination, normalized));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("Payload содержит небезопасный путь.");
                    }
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (var input = entry.Open())
                    using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        input.CopyTo(output);
                    }
                }
            }
        }
#endif

        private static int RunUninstaller(string[] args)
        {
            if (args.Length == 4 && string.Equals(args[0], "--finish-uninstall", StringComparison.Ordinal))
            {
                return FinishUninstall(args);
            }

            if (args.Length != 0 && !(args.Length == 2 && string.Equals(args[0], "--uninstall", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("Некорректные параметры uninstaller.");
            }
            var installDirectory = args.Length == 2 ? args[1] : AppDomain.CurrentDomain.BaseDirectory;
            installDirectory = ValidateInstallDirectory(installDirectory, allowMissing: false);
            using (var form = new UninstallForm(installDirectory))
            {
                if (form.ShowDialog() != DialogResult.OK)
                {
                    return 1;
                }
                LaunchFinishUninstall(installDirectory, form.RemoveUserData);
                return 0;
            }
        }

        private static int FinishUninstall(string[] args)
        {
            if (args.Length != 4 || !int.TryParse(args[2], out var waitPid))
            {
                throw new InvalidOperationException("Некорректная команда завершения удаления.");
            }
            var installDirectory = ValidateInstallDirectory(args[1], allowMissing: false);
            RequireRegisteredOwnership(installDirectory);
            var removeData = string.Equals(args[3], "remove-data", StringComparison.Ordinal);
            try
            {
                using (var process = Process.GetProcessById(waitPid))
                {
                    process.WaitForExit(15000);
                }
            }
            catch (ArgumentException)
            {
            }

            StopInstalledProcesses(installDirectory);
            EnsureTreeHasNoReparsePoints(installDirectory);
            if (Directory.Exists(installDirectory) && HasValidMarker(installDirectory))
            {
                DeleteTreeNoReparse(installDirectory);
            }
            RemoveRegistrationIfOwned(installDirectory);
            if (removeData)
            {
                var data = Path.GetFullPath(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "HandyDualTranslatorBridge"));
                if (Directory.Exists(data))
                {
                    DeleteTreeNoReparse(data);
                }
            }

            MessageBox.Show("Приложение удалено. Настройки Handy не изменялись.", ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            MoveFileEx(Assembly.GetExecutingAssembly().Location, null, MoveFileDelayUntilReboot);
            return 0;
        }

        private static void LaunchFinishUninstall(string installDirectory, bool removeData)
        {
            var helper = Path.Combine(Path.GetTempPath(), "HandyDualTranslatorBridge.Uninstall." + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(Assembly.GetExecutingAssembly().Location, helper, false);
            var currentPid = Process.GetCurrentProcess().Id;
            var arguments = "--finish-uninstall " + Quote(installDirectory) + " " + currentPid + " " + (removeData ? "remove-data" : "keep-data");
            Process.Start(new ProcessStartInfo(helper, arguments) { UseShellExecute = false });
        }

#if !UNINSTALL_ONLY
        private static void LaunchInstalledUninstaller(string requestedInstallDirectory)
        {
            var installDirectory = ValidateInstallDirectory(requestedInstallDirectory, allowMissing: false);
            var uninstaller = Path.Combine(installDirectory, UninstallExeName);
            if (!File.Exists(uninstaller))
            {
                throw new FileNotFoundException("Uninstaller не найден.", uninstaller);
            }
            Process.Start(new ProcessStartInfo(uninstaller, "--uninstall " + Quote(installDirectory)) { UseShellExecute = true });
        }
#endif

        private static string ValidateInstallDirectory(string path, bool allowMissing)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new InvalidOperationException("Каталог установки не задан.");
            }
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var rootValue = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(rootValue) || rootValue.StartsWith(@"\\", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Разрешён только локальный абсолютный каталог установки.");
            }
            var root = rootValue.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(full, userProfile, StringComparison.OrdinalIgnoreCase) ||
                full.Length < root.Length + 8)
            {
                throw new InvalidOperationException("Выбран слишком широкий каталог установки.");
            }
            if (File.Exists(full))
            {
                throw new InvalidOperationException("Путь установки указывает на файл.");
            }
            EnsurePathHasNoReparsePoints(full);
            if (!allowMissing && (!Directory.Exists(full) || !HasValidMarker(full)))
            {
                throw new InvalidOperationException("Каталог не содержит marker Handy Dual Translator Bridge.");
            }
            return full;
        }

        private static bool HasValidMarker(string directory)
        {
            var marker = Path.Combine(directory, MarkerName);
            if (!File.Exists(marker))
            {
                return false;
            }
            var lines = File.ReadAllLines(marker, Encoding.UTF8);
            return lines.Length >= 2 && lines[0] == "product_id=" + ProductId && lines[1].StartsWith("version=", StringComparison.Ordinal);
        }

        private static void WriteMarker(string directory)
        {
            File.WriteAllText(
                Path.Combine(directory, MarkerName),
                "product_id=" + ProductId + Environment.NewLine + "version=" + ProductVersion + Environment.NewLine,
                new UTF8Encoding(false));
        }

        private static void ValidatePayload(string directory)
        {
            var required = new[]
            {
                Path.Combine(directory, AppExeName),
                Path.Combine(directory, UninstallExeName),
                Path.Combine(directory, NativeHostName + ".json"),
                Path.Combine(directory, "extension", "manifest.json")
            };
            foreach (var path in required)
            {
                if (!File.Exists(path))
                {
                    throw new InvalidOperationException("Payload неполон: " + path);
                }
            }
        }

        private static void RewriteNativeManifest(string manifestPath, string installDirectory)
        {
            var json = File.ReadAllText(manifestPath, Encoding.UTF8);
            if (json.IndexOf("__INSTALL_DIR__", StringComparison.Ordinal) < 0)
            {
                throw new InvalidOperationException("Native Messaging manifest не содержит placeholder.");
            }
            json = json.Replace("__INSTALL_DIR__", installDirectory.Replace("\\", "\\\\"));
            File.WriteAllText(manifestPath, json, new UTF8Encoding(false));
        }

        private static void SetRegistryDefault(string keyPath, string value)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Не удалось создать HKCU registry key.");
                }
                key.SetValue(string.Empty, value, RegistryValueKind.String);
            }
        }

        private static void SetStartup(string installDirectory, bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Не удалось открыть HKCU Run.");
                }
                if (enabled)
                {
                    key.SetValue(RunValueName, Quote(Path.Combine(installDirectory, AppExeName)), RegistryValueKind.String);
                }
                else
                {
                    key.DeleteValue(RunValueName, false);
                }
            }
        }

        private static void RegisterUninstall(string installDirectory)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Не удалось зарегистрировать uninstall.");
                }
                var uninstaller = Path.Combine(installDirectory, UninstallExeName);
                key.SetValue("DisplayName", ProductName, RegistryValueKind.String);
                key.SetValue("DisplayVersion", ProductVersion, RegistryValueKind.String);
                key.SetValue("Publisher", "Local user install", RegistryValueKind.String);
                key.SetValue("InstallLocation", installDirectory, RegistryValueKind.String);
                key.SetValue("UninstallString", Quote(uninstaller) + " --uninstall " + Quote(installDirectory), RegistryValueKind.String);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 0, RegistryValueKind.DWord);
                var bytes = Directory.EnumerateFiles(installDirectory, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
                key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, Math.Max(1, bytes / 1024)), RegistryValueKind.DWord);
            }
        }

        private static void RemoveRegistrationIfOwned(string installDirectory)
        {
            var manifest = Path.Combine(installDirectory, NativeHostName + ".json");
            var deleteNativeKey = false;
            using (var key = Registry.CurrentUser.OpenSubKey(NativeHostKeyPath, true))
            {
                if (key != null && PathEquals(key.GetValue(string.Empty) as string, manifest))
                {
                    if (key.GetValueNames().Length == 1 && key.GetSubKeyNames().Length == 0)
                    {
                        deleteNativeKey = true;
                    }
                    else
                    {
                        key.DeleteValue(string.Empty, false);
                    }
                }
            }
            if (deleteNativeKey)
            {
                Registry.CurrentUser.DeleteSubKeyTree(NativeHostKeyPath, false);
            }
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
            {
                var value = key == null ? null : key.GetValue(RunValueName) as string;
                var expected = Quote(Path.Combine(installDirectory, AppExeName));
                if (key != null && string.Equals(value, expected, StringComparison.OrdinalIgnoreCase))
                {
                    key.DeleteValue(RunValueName, false);
                }
            }
            using (var key = Registry.CurrentUser.OpenSubKey(UninstallKeyPath))
            {
                var location = key == null ? null : key.GetValue("InstallLocation") as string;
                if (PathEquals(location, installDirectory))
                {
                    Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, false);
                }
            }
        }

        private static void StopInstalledProcesses(string installDirectory)
        {
            var expected = Path.GetFullPath(Path.Combine(installDirectory, AppExeName));
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AppExeName)))
            {
                try
                {
                    var actual = process.MainModule == null ? null : process.MainModule.FileName;
                    if (!PathEquals(actual, expected))
                    {
                        continue;
                    }
                    if (process.MainWindowHandle != IntPtr.Zero)
                    {
                        process.CloseMainWindow();
                        process.WaitForExit(1500);
                    }
                    if (!process.HasExited)
                    {
                        process.Kill();
                        process.WaitForExit(5000);
                    }
                }
                catch (Exception exception)
                {
                    if (!(exception is InvalidOperationException) && !(exception is System.ComponentModel.Win32Exception))
                    {
                        throw;
                    }
                }
                finally
                {
                    process.Dispose();
                }
            }
        }

        private static void TryStopInstalledProcesses(string installDirectory)
        {
            try
            {
                StopInstalledProcesses(installDirectory);
            }
            catch
            {
            }
        }

        private static void RequireRegisteredOwnership(string installDirectory)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(UninstallKeyPath))
            {
                var registered = key == null ? null : key.GetValue("InstallLocation") as string;
                var uninstall = key == null ? null : key.GetValue("UninstallString") as string;
                var expectedUninstaller = Path.Combine(installDirectory, UninstallExeName);
                if (!PathEquals(registered, installDirectory) ||
                    !string.Equals(uninstall, Quote(expectedUninstaller) + " --uninstall " + Quote(installDirectory), StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Удаление остановлено: registry-запись не подтверждает владение каталогом.");
                }
            }
        }

        private static void EnsurePathHasNoReparsePoints(string path)
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root))
            {
                throw new InvalidOperationException("Путь не имеет локального корня.");
            }
            var current = root;
            var remainder = full.Substring(root.Length);
            foreach (var segment in remainder.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                if (!Directory.Exists(current) && !File.Exists(current))
                {
                    break;
                }
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidOperationException("Reparse/junction-пути не разрешены: " + current);
                }
            }
        }

        private static void DeleteTreeNoReparse(string directory)
        {
            var full = Path.GetFullPath(directory);
            EnsureTreeHasNoReparsePoints(full);
            const int attempts = 20;
            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                try
                {
                    Directory.Delete(full, true);
                    return;
                }
                catch (IOException) when (attempt < attempts)
                {
                    Thread.Sleep(250);
                }
                catch (UnauthorizedAccessException) when (attempt < attempts)
                {
                    Thread.Sleep(250);
                }
            }
        }

        private static void EnsureTreeHasNoReparsePoints(string directory)
        {
            var full = Path.GetFullPath(directory);
            EnsurePathHasNoReparsePoints(full);
            var pending = new Stack<string>();
            pending.Push(full);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                foreach (var entry in Directory.EnumerateFileSystemEntries(current))
                {
                    if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                    {
                        throw new InvalidOperationException("Удаление остановлено из-за reparse/junction: " + entry);
                    }
                    if (Directory.Exists(entry))
                    {
                        pending.Push(entry);
                    }
                }
            }
        }

        private static void TryDeleteTreeNoReparse(string directory)
        {
            try
            {
                DeleteTreeNoReparse(directory);
            }
            catch
            {
            }
        }

        private static void StartBridge(string installDirectory)
        {
            var app = Path.Combine(installDirectory, AppExeName);
            Process.Start(new ProcessStartInfo(app, "--show") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Normal });
        }

        private static bool PathEquals(string left, string right)
        {
            try
            {
                return !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right) &&
                       string.Equals(Path.GetFullPath(left.Trim('"')), Path.GetFullPath(right.Trim('"')), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception exception)
            {
                if (exception is ArgumentException || exception is NotSupportedException || exception is PathTooLongException)
                {
                    return false;
                }
                throw;
            }
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private sealed class RegistryValueSnapshot
        {
            private readonly RegistryKey _root;
            private readonly string _keyPath;
            private readonly string _valueName;
            private readonly bool _exists;
            private readonly object _value;
            private readonly RegistryValueKind _kind;

            private RegistryValueSnapshot(RegistryKey root, string keyPath, string valueName, bool exists, object value, RegistryValueKind kind)
            {
                _root = root;
                _keyPath = keyPath;
                _valueName = valueName;
                _exists = exists;
                _value = value;
                _kind = kind;
            }

            public static RegistryValueSnapshot Capture(RegistryKey root, string keyPath, string valueName = "")
            {
                using (var key = root.OpenSubKey(keyPath))
                {
                    var names = key == null ? new string[0] : key.GetValueNames();
                    var exists = names.Contains(valueName, StringComparer.OrdinalIgnoreCase);
                    return new RegistryValueSnapshot(
                        root,
                        keyPath,
                        valueName,
                        exists,
                        exists ? key.GetValue(valueName) : null,
                        exists ? key.GetValueKind(valueName) : RegistryValueKind.String);
                }
            }

            public void Restore()
            {
                using (var key = _root.CreateSubKey(_keyPath))
                {
                    if (key == null)
                    {
                        return;
                    }
                    if (_exists)
                    {
                        key.SetValue(_valueName, _value, _kind);
                    }
                    else
                    {
                        key.DeleteValue(_valueName, false);
                    }
                }
            }
        }

        private sealed class RegistryKeySnapshot
        {
            private readonly RegistryKey _root;
            private readonly string _keyPath;
            private readonly Dictionary<string, RegistryEntry> _values;
            private readonly bool _existed;

            private RegistryKeySnapshot(RegistryKey root, string keyPath, bool existed, Dictionary<string, RegistryEntry> values)
            {
                _root = root;
                _keyPath = keyPath;
                _existed = existed;
                _values = values;
            }

            public static RegistryKeySnapshot Capture(RegistryKey root, string keyPath)
            {
                using (var key = root.OpenSubKey(keyPath))
                {
                    var values = new Dictionary<string, RegistryEntry>(StringComparer.OrdinalIgnoreCase);
                    if (key != null)
                    {
                        foreach (var name in key.GetValueNames())
                        {
                            values[name] = new RegistryEntry(key.GetValue(name), key.GetValueKind(name));
                        }
                    }
                    return new RegistryKeySnapshot(root, keyPath, key != null, values);
                }
            }

            public void Restore()
            {
                if (!_existed)
                {
                    _root.DeleteSubKeyTree(_keyPath, false);
                    return;
                }
                _root.DeleteSubKeyTree(_keyPath, false);
                using (var key = _root.CreateSubKey(_keyPath))
                {
                    foreach (var item in _values)
                    {
                        key.SetValue(item.Key, item.Value.Value, item.Value.Kind);
                    }
                }
            }

            private sealed class RegistryEntry
            {
                public RegistryEntry(object value, RegistryValueKind kind)
                {
                    Value = value;
                    Kind = kind;
                }

                public object Value { get; private set; }
                public RegistryValueKind Kind { get; private set; }
            }
        }

#if !UNINSTALL_ONLY
        private enum SetupOperation
        {
            InstallOrRepair,
            Uninstall
        }

        private sealed class SetupForm : Form
        {
            private readonly TextBox _path = new TextBox();
            private readonly CheckBox _startup = new CheckBox();

            public SetupForm(string defaultPath)
            {
                Text = "Установка Handy Dual Translator";
                Width = 720;
                Height = 340;
                StartPosition = FormStartPosition.CenterScreen;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                Font = new Font("Segoe UI", 10F, FontStyle.Regular);
                BackColor = Color.White;

                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 5 };
                layout.Controls.Add(new Label
                {
                    Text = "Установить Handy Dual Translator\r\n" +
                           "Перевод диктовки с русского на английский. Версия " + ProductVersion + ".",
                    AutoSize = true,
                    Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold)
                });
                var pathPanel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
                pathPanel.Controls.Add(new Label { Text = "Папка установки", AutoSize = true, Padding = new Padding(0, 5, 8, 0) });
                _path.Text = defaultPath;
                _path.Width = 500;
                pathPanel.Controls.Add(_path);
                var browse = new Button { Text = "Обзор...", AutoSize = true };
                browse.Click += delegate
                {
                    using (var dialog = new FolderBrowserDialog { SelectedPath = _path.Text, ShowNewFolderButton = true })
                    {
                        if (dialog.ShowDialog(this) == DialogResult.OK) _path.Text = dialog.SelectedPath;
                    }
                };
                pathPanel.Controls.Add(browse);
                layout.Controls.Add(pathPanel);
                _startup.Text = "Запускать Handy Dual Translator вместе с Windows";
                _startup.AutoSize = true;
                _startup.Checked = true;
                layout.Controls.Add(_startup);
                layout.Controls.Add(new Label
                {
                    Text = "При обновлении текущая установка сохраняется для автоматического отката. Удаление по умолчанию сохраняет ваши настройки приложения.",
                    AutoSize = true,
                    MaximumSize = new Size(620, 0)
                });
                var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
                buttons.Controls.Add(MakeButton("Отмена", delegate { DialogResult = DialogResult.Cancel; Close(); }));
                buttons.Controls.Add(MakeButton("Удалить...", delegate { SelectedOperation = SetupOperation.Uninstall; DialogResult = DialogResult.OK; Close(); }));
                buttons.Controls.Add(MakeButton("Установить / обновить", delegate { SelectedOperation = SetupOperation.InstallOrRepair; DialogResult = DialogResult.OK; Close(); }));
                layout.Controls.Add(buttons);
                Controls.Add(layout);
            }

            public SetupOperation SelectedOperation { get; private set; }
            public string InstallDirectory { get { return _path.Text; } }
            public bool EnableStartup { get { return _startup.Checked; } }
        }
#endif

        private sealed class UninstallForm : Form
        {
            private readonly CheckBox _removeData = new CheckBox();

            public UninstallForm(string installDirectory)
            {
                Text = "Удаление Handy Dual Translator";
                Width = 620;
                Height = 230;
                StartPosition = FormStartPosition.CenterScreen;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), FlowDirection = FlowDirection.TopDown };
                layout.Controls.Add(new Label { Text = "Удалить приложение из:\r\n" + installDirectory, AutoSize = true, MaximumSize = new Size(560, 0) });
                _removeData.Text = "Также удалить %APPDATA%\\HandyDualTranslatorBridge (необратимо)";
                _removeData.AutoSize = true;
                layout.Controls.Add(_removeData);
                layout.Controls.Add(new Label { Text = "Настройки и binary Handy не изменяются.", AutoSize = true });
                var buttons = new FlowLayoutPanel { AutoSize = true };
                buttons.Controls.Add(MakeButton("Удалить", delegate { DialogResult = DialogResult.OK; Close(); }));
                buttons.Controls.Add(MakeButton("Отмена", delegate { DialogResult = DialogResult.Cancel; Close(); }));
                layout.Controls.Add(buttons);
                Controls.Add(layout);
            }

            public bool RemoveUserData { get { return _removeData.Checked; } }
        }

        private static Button MakeButton(string text, Action action)
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += delegate { action(); };
            return button;
        }
    }
}
