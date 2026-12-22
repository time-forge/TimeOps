using System.Diagnostics;
using System.Text;

namespace TimeOps.Security.Tests;

/// <summary>
/// Writes a fake tool (a shell script) that a test runs right away. Written by a short-lived <c>sh</c>, never through a
/// file handle of the test process: on Linux a process started by another test in that moment inherits the open
/// handle until its own exec, and running the script then fails with "Text file busy" (ETXTBSY). Linked into every
/// test project that fakes a tool, like <see cref="TestTraits"/>.
/// </summary>
internal static class ExecutableScript
{
    /// <summary>Writes <paramref name="content"/> to <paramref name="path"/> with mode 700 (owner read, write, run).</summary>
    public static void Write(string path, string content)
    {
        var start = new ProcessStartInfo("/bin/sh")
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        foreach (var arg in new[] { "-c", "cat > \"$1\" && chmod 700 \"$1\"", "sh", path })
            start.ArgumentList.Add(arg);
        using var writer = Process.Start(start)!;
        writer.StandardInput.Write(content);
        writer.StandardInput.Close();
        var error = writer.StandardError.ReadToEnd();
        writer.WaitForExit();
        if (writer.ExitCode != 0) throw new IOException($"Could not write {path}: {error}");
    }
}
