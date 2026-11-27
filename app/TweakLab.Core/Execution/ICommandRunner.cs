using System;
using System.Diagnostics;
using System.Text;

namespace TweakLab.Core.Execution;

public sealed record CommandResult(int ExitCode, string StdOut, string StdErr);

public interface ICommandRunner
{
    CommandResult Run(string fileName, string arguments, int timeoutMs = 60000);
}

public sealed class ProcessCommandRunner : ICommandRunner
{
    public CommandResult Run(string fileName, string arguments, int timeoutMs = 60000)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var proc = new Process { StartInfo = psi };
        proc.Start();

        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();

        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"Command '{fileName} {arguments}' timed out after {timeoutMs} ms.");
        }

        string stdout = outTask.GetAwaiter().GetResult();
        string stderr = errTask.GetAwaiter().GetResult();
        return new CommandResult(proc.ExitCode, stdout ?? string.Empty, stderr ?? string.Empty);
    }
}
