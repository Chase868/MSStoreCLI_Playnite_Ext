using System;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace StoreCliInstaller
{
    internal sealed class StoreCliClient
    {
        private const int SearchTimeoutMilliseconds = 90000;
        private static readonly Regex DownloadProgress = new Regex(
            @"^\s*Downloading:\s*(?<percent>\d{1,3})%\s*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private readonly bool showCommandWindow;

        public StoreCliClient(bool showCommandWindow = false)
        {
            this.showCommandWindow = showCommandWindow;
        }

        public CliResult Search(
            string gameName,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return Run(
                "search " + QuoteArgument(gameName) + " --type games",
                SearchTimeoutMilliseconds,
                cancellationToken);
        }

        public CliResult GetPublisherProducts(
            string publisher,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return Run(
                "publisher " + QuoteArgument(publisher),
                SearchTimeoutMilliseconds,
                cancellationToken);
        }

        public CliResult ShowProduct(string productId)
        {
            return Run("show " + QuoteArgument(productId), SearchTimeoutMilliseconds);
        }

        public CliResult Install(
            string productId,
            CancellationToken cancellationToken = default(CancellationToken),
            Action processStarted = null)
        {
            return Run(
                "install " + QuoteArgument(productId),
                Timeout.Infinite,
                cancellationToken,
                null,
                showCommandWindow,
                processStarted);
        }

        public CliResult Install(
            string productId,
            Action<int> progressChanged,
            CancellationToken cancellationToken = default(CancellationToken),
            Action processStarted = null)
        {
            return Run(
                "install " + QuoteArgument(productId),
                Timeout.Infinite,
                cancellationToken,
                showCommandWindow ? null : progressChanged,
                showCommandWindow,
                processStarted);
        }

        internal static bool TryParseInstallProgress(string line, out int percent)
        {
            percent = 0;
            var match = DownloadProgress.Match(line ?? string.Empty);
            return match.Success &&
                int.TryParse(match.Groups["percent"].Value, out percent) &&
                percent >= 0 &&
                percent <= 100;
        }

        private static CliResult Run(
            string arguments,
            int timeoutMilliseconds,
            CancellationToken cancellationToken = default(CancellationToken),
            Action<int> progressChanged = null,
            bool showCommandWindow = false,
            Action processStarted = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var startInfo = new ProcessStartInfo
            {
                FileName = "store.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = !showCommandWindow,
                RedirectStandardOutput = !showCommandWindow,
                RedirectStandardError = !showCommandWindow
            };

            if (!showCommandWindow)
            {
                startInfo.StandardOutputEncoding = new UTF8Encoding(false);
                startInfo.StandardErrorEncoding = new UTF8Encoding(false);
            }

            using (var process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    throw new InvalidOperationException("Windows did not start store.exe.");
                }

                processStarted?.Invoke();

                var output = new StringBuilder();
                var error = new StringBuilder();
                var outputTask = showCommandWindow
                    ? Task.CompletedTask
                    : ReadOutputAsync(process.StandardOutput, output, progressChanged);
                var errorTask = showCommandWindow
                    ? Task.CompletedTask
                    : ReadOutputAsync(process.StandardError, error, progressChanged);

                using (cancellationToken.Register(() => TryKill(process)))
                {
                    if (timeoutMilliseconds == Timeout.Infinite)
                    {
                        process.WaitForExit();
                    }
                    else if (!process.WaitForExit(timeoutMilliseconds))
                    {
                        TryKill(process);
                        process.WaitForExit();
                        Task.WaitAll(outputTask, errorTask);
                        cancellationToken.ThrowIfCancellationRequested();
                        throw new TimeoutException("The Store CLI did not respond before the search timeout.");
                    }
                }

                Task.WaitAll(outputTask, errorTask);
                cancellationToken.ThrowIfCancellationRequested();
                return new CliResult(process.ExitCode, output.ToString(), error.ToString());
            }
        }

        private static void TryKill(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
            }
        }

        private static async Task ReadOutputAsync(
            System.IO.StreamReader reader,
            StringBuilder output,
            Action<int> progressChanged)
        {
            while (true)
            {
                var line = await reader.ReadLineAsync().ConfigureAwait(false);
                if (line == null)
                {
                    return;
                }

                if (output.Length > 0)
                {
                    output.AppendLine();
                }

                output.Append(line);
                if (TryParseInstallProgress(line, out var percent))
                {
                    progressChanged?.Invoke(percent);
                }
            }
        }

        private static string QuoteArgument(string value)
        {
            value = value ?? string.Empty;
            var builder = new StringBuilder(value.Length + 2);
            builder.Append('"');

            var backslashCount = 0;
            foreach (var character in value)
            {
                if (character == '\\')
                {
                    backslashCount++;
                    continue;
                }

                if (character == '"')
                {
                    builder.Append('\\', backslashCount * 2 + 1);
                    builder.Append('"');
                    backslashCount = 0;
                    continue;
                }

                builder.Append('\\', backslashCount);
                builder.Append(character);
                backslashCount = 0;
            }

            builder.Append('\\', backslashCount * 2);
            builder.Append('"');
            return builder.ToString();
        }
    }

    internal sealed class CliResult
    {
        public int ExitCode { get; }

        public string Output { get; }

        public string Error { get; }

        public CliResult(int exitCode, string output, string error)
        {
            ExitCode = exitCode;
            Output = output ?? string.Empty;
            Error = error ?? string.Empty;
        }

        public string GetFailureDetails()
        {
            var error = Error.Trim();
            var output = Output.Trim();
            if (string.IsNullOrEmpty(error) && string.IsNullOrEmpty(output))
            {
                return $"Exit code: {ExitCode}.";
            }

            var message = string.IsNullOrEmpty(error)
                ? output
                : string.IsNullOrEmpty(output)
                    ? error
                    : error + Environment.NewLine + output;
            return message + Environment.NewLine + $"Exit code: {ExitCode}.";
        }
    }
}
