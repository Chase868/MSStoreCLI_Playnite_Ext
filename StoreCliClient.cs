using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StoreCliInstaller
{
    internal sealed class StoreCliClient
    {
        private const int SearchTimeoutMilliseconds = 90000;

        public CliResult Search(string gameName)
        {
            return Run("search " + QuoteArgument(gameName) + " --type games", SearchTimeoutMilliseconds);
        }

        public CliResult GetPublisherProducts(string publisher)
        {
            return Run("publisher " + QuoteArgument(publisher), SearchTimeoutMilliseconds);
        }

        public CliResult ShowProduct(string productId)
        {
            return Run("show " + QuoteArgument(productId), SearchTimeoutMilliseconds);
        }

        public CliResult Install(string productId)
        {
            return Run("install " + QuoteArgument(productId), Timeout.Infinite);
        }

        private static CliResult Run(string arguments, int timeoutMilliseconds)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "store.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };

            using (var process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    throw new InvalidOperationException("Windows did not start store.exe.");
                }

                var outputTask = process.StandardOutput.ReadToEndAsync();
                var errorTask = process.StandardError.ReadToEndAsync();

                if (timeoutMilliseconds == Timeout.Infinite)
                {
                    process.WaitForExit();
                }
                else if (!process.WaitForExit(timeoutMilliseconds))
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (InvalidOperationException) when (process.HasExited)
                    {
                    }

                    process.WaitForExit();
                    Task.WaitAll(outputTask, errorTask);
                    throw new TimeoutException("The Store CLI did not respond before the search timeout.");
                }

                Task.WaitAll(outputTask, errorTask);
                return new CliResult(process.ExitCode, outputTask.Result, errorTask.Result);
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
    }
}
