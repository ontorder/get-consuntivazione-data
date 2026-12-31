using System.Diagnostics;
using System.Text;

namespace Planet.Consuntivazione.Collectors;

/// <summary>Runs a command-line program that is already installed and signed in (git, gh) and returns what it printed.</summary>
public static class ExternalProgram
{
    /// <param name="allowFailure">When true a non-zero exit gives an empty string instead of an exception.</param>
    public static async Task<string> RunAsync(
        string program,
        string? workingDirectory,
        IEnumerable<string> arguments,
        bool allowFailure,
        CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (workingDirectory is not null)
            start.WorkingDirectory = workingDirectory;
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {program}.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0 && !allowFailure)
            throw new InvalidOperationException($"{program} {start.ArgumentList[0]} exited with {process.ExitCode}: {(await error).Trim()}");
        return process.ExitCode == 0 ? await output : "";
    }
}
