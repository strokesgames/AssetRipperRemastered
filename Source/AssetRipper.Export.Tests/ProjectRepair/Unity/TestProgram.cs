using System.Text;

namespace AssetRipper.Export.Tests.ProjectRepair.Unity;

/// <summary>
/// A script for the shell of the system that plays the role of another program.
/// </summary>
internal sealed class TestProgram
{
	/// <summary>
	/// Long enough to be sure that a program did not end by itself.
	/// </summary>
	private const int LongSeconds = 120;

	private readonly StringBuilder script = new(OperatingSystem.IsWindows() ? "@echo off\r\n" : "#!/bin/sh\n");

	/// <summary>
	/// Adds a command, which is not the same on Windows and on other systems.
	/// </summary>
	public TestProgram Add(string windows, string other)
	{
		script.Append(OperatingSystem.IsWindows() ? $"{windows}\r\n" : $"{other}\n");
		return this;
	}

	/// <summary>
	/// Copies a file. The paths can be relative to the folder that the program starts in.
	/// </summary>
	public TestProgram Copy(string source, string target)
	{
		return Add($"copy /y \"{source.Replace('/', '\\')}\" \"{target.Replace('/', '\\')}\" > nul", $"cp \"{source}\" \"{target}\"");
	}

	/// <summary>
	/// Creates a file, which shows that the script has come this far.
	/// </summary>
	public TestProgram CreateFile(string path)
	{
		return Add($"echo.> \"{path}\"", $"echo > '{path}'");
	}

	/// <summary>
	/// Runs until somebody ends it.
	/// </summary>
	public TestProgram Hang()
	{
		return Add($"ping -n {LongSeconds} 127.0.0.1 > nul", $"sleep {LongSeconds}");
	}

	/// <summary>
	/// Uses the processor until somebody ends it.
	/// </summary>
	public TestProgram Work()
	{
		// A loop with a jump reads the script again and again, and then it mostly waits for the disk.
		return Add("for /l %%i in (1,0,2) do rem", "while true; do :; done");
	}

	/// <summary>
	/// Starts another program that goes on alone.
	/// </summary>
	/// <param name="seconds">How long it runs if nobody ends it.</param>
	public TestProgram StartChild(int seconds = LongSeconds)
	{
		return Add($"start \"\" /b ping -n {seconds} 127.0.0.1 > nul", $"sleep {seconds} > /dev/null 2>&1 &");
	}

	/// <summary>
	/// Waits about a second. On Windows, this is another program than the one that <see cref="StartChild"/> starts.
	/// </summary>
	public TestProgram Pause()
	{
		// It waits for a message that nobody sends. The name keeps two of them apart.
		return Add($"waitfor /t 1 T{Guid.NewGuid():N} > nul 2>&1", "sleep 1");
	}

	/// <summary>
	/// Writes the script.
	/// </summary>
	/// <param name="folder">The folder for it.</param>
	/// <param name="name">Its name without an extension.</param>
	/// <returns>The path of the program.</returns>
	public string Save(string folder, string name)
	{
		Directory.CreateDirectory(folder);
		string path = Path.Combine(folder, OperatingSystem.IsWindows() ? $"{name}.cmd" : name);
		File.WriteAllText(path, script.ToString());
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		}
		return path;
	}
}
