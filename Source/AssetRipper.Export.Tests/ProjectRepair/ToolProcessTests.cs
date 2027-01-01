using AssetRipper.Export.UnityProjects.ProjectRepair;
using System.ComponentModel;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.ProjectRepair;

/// <summary>
/// Tests <see cref="ToolProcess"/> with the shell of the system.
/// </summary>
internal class ToolProcessTests
{
	/// <summary>
	/// Long enough to be sure that a program did not end by itself.
	/// </summary>
	private const int LongSeconds = 120;

	private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

	[Test]
	public async Task ResultHasBothOutputsAndTheExitCode()
	{
		ToolResult result = RunShell(OperatingSystem.IsWindows() ? "echo one& echo two>&2& exit 3" : "echo one; echo two >&2; exit 3");

		using (Assert.Multiple())
		{
			await Assert.That(result.ExitCode).IsEqualTo(3);
			await Assert.That(result.Output.Split('\n').Select(line => line.Trim())).IsEquivalentTo(["one", "two", ""]);
		}
	}

	[Test]
	[NotInParallel("Environment")]
	public async Task VariablesOfTheRuntimeAreNotHandedOn()
	{
		string name = $"AssetRipperTests_{Guid.NewGuid():N}";
		string[] removed = [$"DOTNET_{name}", $"CORECLR_{name}", $"COMPlus_{name}"];
		string[] kept = [name, $"MY_DOTNET_{name}"];
		try
		{
			foreach (string variable in (string[])[.. removed, .. kept])
			{
				Environment.SetEnvironmentVariable(variable, "1");
			}

			string output = RunShell(OperatingSystem.IsWindows() ? "set" : "env").Output;

			using (Assert.Multiple())
			{
				foreach (string variable in removed)
				{
					await Assert.That(output.Split('\n').Any(line => line.StartsWith($"{variable}=", StringComparison.Ordinal))).IsFalse().Because(variable);
				}
				foreach (string variable in kept)
				{
					await Assert.That(output.Split('\n').Any(line => line.StartsWith($"{variable}=", StringComparison.Ordinal))).IsTrue().Because(variable);
				}
			}
		}
		finally
		{
			foreach (string variable in (string[])[.. removed, .. kept])
			{
				Environment.SetEnvironmentVariable(variable, null);
			}
		}
	}

	[Test]
	public async Task CancelEndsTheProgram()
	{
		using CancellationTokenSource source = new();
		source.CancelAfter(TimeSpan.FromMilliseconds(500));
		(string shell, string option) = Shell;
		long start = Stopwatch.GetTimestamp();

		await Assert.That(() => ToolProcess.Run(shell, [option, Wait], Path.GetTempPath(), source.Token)).Throws<OperationCanceledException>();
		await Assert.That(Stopwatch.GetElapsedTime(start)).IsLessThan(Limit);
	}

	[Test]
	public async Task EndEndsTheChildrenToo()
	{
		// The shell starts another program, which has this file open.
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"ToolProcess_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		try
		{
			using ToolProcess tool = StartShell($"{Wait} > output.txt", folder);
			bool ended = tool.WaitForExit(TimeSpan.FromMilliseconds(500));
			await Assert.That(ended).IsFalse();
			await Assert.That(() => tool.Result).Throws<InvalidOperationException>();

			tool.End();
			tool.End();

			using (Assert.Multiple())
			{
				await Assert.That(tool.WaitForExit(Limit)).IsTrue();
				await Assert.That(tool.Result.ExitCode).IsNotEqualTo(0);
				// Windows does not delete a file that a program has open. Other systems do, so this only checks something there.
				await Assert.That(await TryDelete(folder)).IsTrue();
			}
		}
		finally
		{
			await TryDelete(folder);
		}
	}

	[Test]
	public async Task DisposeEndsTheProgram()
	{
		int id;
		using (ToolProcess tool = StartShell(Wait, Path.GetTempPath()))
		{
			id = tool.Id;
		}

		await Assert.That(IsRunning(id)).IsFalse();
	}

	[Test]
	public async Task AMissingProgramIsAnException()
	{
		await Assert.That(() => ToolProcess.Start(Path.Combine(Path.GetTempPath(), "AssetRipperTests", "missing"), [], Path.GetTempPath())).Throws<Win32Exception>();
	}

	private static (string Program, string Option) Shell => OperatingSystem.IsWindows() ? ("cmd.exe", "/c") : ("/bin/sh", "-c");

	/// <summary>
	/// Another program that runs for <see cref="LongSeconds"/>, so that the shell has a child.
	/// </summary>
	private static string Wait => OperatingSystem.IsWindows() ? $"ping -n {LongSeconds} 127.0.0.1" : $"sleep {LongSeconds}; echo done";

	private static ToolResult RunShell(string command)
	{
		(string shell, string option) = Shell;
		return ToolProcess.Run(shell, [option, command], Path.GetTempPath(), CancellationToken.None);
	}

	private static ToolProcess StartShell(string command, string folder)
	{
		(string shell, string option) = Shell;
		return ToolProcess.Start(shell, [option, command], folder);
	}

	/// <summary>
	/// The system needs a moment to close the files of a program that has ended.
	/// </summary>
	private static async Task<bool> TryDelete(string folder)
	{
		long start = Stopwatch.GetTimestamp();
		while (Directory.Exists(folder))
		{
			try
			{
				Directory.Delete(folder, true);
			}
			catch (IOException) when (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(10))
			{
				await Task.Delay(100);
			}
			catch (IOException)
			{
				return false;
			}
		}
		return true;
	}

	private static bool IsRunning(int id)
	{
		try
		{
			using Process process = Process.GetProcessById(id);
			return !process.HasExited;
		}
		catch (ArgumentException)
		{
			return false;
		}
	}
}
