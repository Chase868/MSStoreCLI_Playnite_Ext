using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using System.Threading.Tasks;

namespace StoreCliInstaller
{
    internal sealed class StoreAppInstallInfo
    {
        public string InstallDirectory { get; }

        public ulong? InstallSize { get; }

        public StoreAppInstallInfo(string installDirectory, ulong? installSize)
        {
            InstallDirectory = installDirectory;
            InstallSize = installSize;
        }
    }

    internal static class StoreAppInstallInfoLocator
    {
        private const int LookupTimeoutMilliseconds = 30000;

        internal static string GetPackageName(string packageFamilyName)
        {
            if (string.IsNullOrWhiteSpace(packageFamilyName))
            {
                return null;
            }

            var separator = packageFamilyName.LastIndexOf('_');
            if (separator <= 0 || separator == packageFamilyName.Length - 1)
            {
                return null;
            }

            foreach (var character in packageFamilyName)
            {
                if (!char.IsLetterOrDigit(character) &&
                    character != '.' &&
                    character != '-' &&
                    character != '_')
                {
                    return null;
                }
            }

            return packageFamilyName.Substring(0, separator);
        }

        internal static string FindInstallDirectory(string packageFamilyName)
        {
            var packageName = GetPackageName(packageFamilyName);
            if (packageName == null)
            {
                return null;
            }

            var script =
                "$ErrorActionPreference = 'Stop'\n" +
                $"$package = Get-AppxPackage -Name '{EscapePowerShellLiteral(packageName)}' " +
                $"| Where-Object {{ $_.PackageFamilyName -eq '{EscapePowerShellLiteral(packageFamilyName)}' }} " +
                "| Select-Object -First 1\n" +
                "if ($null -ne $package) { " +
                "[Console]::Out.Write([Convert]::ToBase64String(" +
                "[System.Text.Encoding]::Unicode.GetBytes($package.InstallLocation))) }\n";

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoLogo -NoProfile -NonInteractive -Command -",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };

            using (var process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    throw new InvalidOperationException("Windows did not start PowerShell.");
                }

                var outputTask = process.StandardOutput.ReadToEndAsync();
                var errorTask = process.StandardError.ReadToEndAsync();
                process.StandardInput.Write(script);
                process.StandardInput.Close();

                if (!process.WaitForExit(LookupTimeoutMilliseconds))
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (InvalidOperationException) when (process.HasExited)
                    {
                    }

                    process.WaitForExit();
                    throw new TimeoutException("Timed out while looking up the installed Store package.");
                }

                try
                {
                    Task.WaitAll(outputTask, errorTask);
                }
                catch (AggregateException exception)
                {
                    throw new IOException(
                        "Could not read the installed Store package lookup result.",
                        exception.Flatten());
                }

                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        $"PowerShell could not look up the installed Store package: {errorTask.Result.Trim()}");
                }

                var encodedPath = outputTask.Result.Trim();
                if (encodedPath.Length == 0)
                {
                    return null;
                }

                string installDirectory;
                try
                {
                    installDirectory = Encoding.Unicode.GetString(Convert.FromBase64String(encodedPath));
                }
                catch (FormatException exception)
                {
                    throw new InvalidOperationException(
                        "PowerShell returned an invalid install directory for the Store package.",
                        exception);
                }

                return Directory.Exists(installDirectory) ? installDirectory : null;
            }
        }

        internal static ulong CalculateInstallSize(string installDirectory)
        {
            var pendingDirectories = new Stack<string>();
            pendingDirectories.Push(installDirectory);
            ulong totalSize = 0;

            while (pendingDirectories.Count > 0)
            {
                var currentDirectory = pendingDirectories.Pop();
                foreach (var filePath in Directory.EnumerateFiles(currentDirectory))
                {
                    var file = new FileInfo(filePath);
                    if ((file.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        checked
                        {
                            totalSize += (ulong)file.Length;
                        }
                    }
                }

                foreach (var directoryPath in Directory.EnumerateDirectories(currentDirectory))
                {
                    var directory = new DirectoryInfo(directoryPath);
                    if ((directory.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        pendingDirectories.Push(directoryPath);
                    }
                }
            }

            return totalSize;
        }

        private static string EscapePowerShellLiteral(string value)
        {
            return value.Replace("'", "''");
        }
    }
}
