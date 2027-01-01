using AssetRipper.Import.Logging;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// A program that the repair started: a tool of the Unity editor, or Unity itself. Nothing else in the repair starts a program.
/// </summary>
/// <remarks>
/// It gets no shell, no window and no input. Its output has to be UTF-8. Disposing it ends it if it still runs, so nothing is left behind
/// after an exception.
/// </remarks>
internal sealed class ToolProcess : IDisposable
{
	/// <summary>
	/// How often <see cref="Run"/> looks if it was cancelled.
	/// </summary>
	private static readonly TimeSpan CancelInterval = TimeSpan.FromMilliseconds(100);

	/// <summary>
	/// How long to wait for the rest of the output after the program has ended. A child that goes on keeps the output open for longer.
	/// </summary>
	private static readonly TimeSpan OutputTime = TimeSpan.FromSeconds(5);

	/// <summary>
	/// How long a program may take to end after it was told to.
	/// </summary>
	private static readonly TimeSpan EndTime = TimeSpan.FromSeconds(30);

	/// <summary>
	/// The beginnings of the names of variables that change how a .NET runtime works or which one is used.
	/// </summary>
	private static readonly string[] RuntimeVariables = ["DOTNET_", "CORECLR_", "COMPlus_"];

	private readonly Process process;
	private readonly StringBuilder output = new();
	private readonly Task reading;
	private bool disposed;

	private ToolProcess(Process process)
	{
		this.process = process;
		Id = process.Id;
		reading = Task.WhenAll(StartReading(process.StandardOutput), StartReading(process.StandardError));
	}

	/// <summary>
	/// Starts a program.
	/// </summary>
	/// <remarks>
	/// The variables of .NET are not handed on. An editor brings its own runtime along, and with <c>DOTNET_ROOT</c> it would look for it in
	/// the wrong place.
	/// </remarks>
	/// <param name="program">The path of the program.</param>
	/// <param name="arguments">Its arguments, which need no quotes.</param>
	/// <param name="workingDirectory">The folder it starts in.</param>
	/// <exception cref="Win32Exception">The program does not exist or cannot be started.</exception>
	public static ToolProcess Start(string program, IReadOnlyList<string> arguments, string workingDirectory)
	{
		ProcessStartInfo start = new(program, arguments);
		start.WorkingDirectory = workingDirectory;
		start.UseShellExecute = false;
		start.CreateNoWindow = true;
		start.RedirectStandardInput = true;
		start.RedirectStandardOutput = true;
		start.RedirectStandardError = true;
		start.StandardOutputEncoding = Encoding.UTF8;
		start.StandardErrorEncoding = Encoding.UTF8;
		foreach (string name in start.Environment.Keys.Where(IsRuntimeVariable).ToList())
		{
			start.Environment.Remove(name);
		}

		Process process = Process.Start(start) ?? throw new Win32Exception($"{Path.GetFileName(program)} could not be started.");
		process.StandardInput.Close();
		return new ToolProcess(process);
	}

	/// <summary>
	/// Runs a program until it ends. When <paramref name="token"/> is cancelled, the program is ended first.
	/// </summary>
	/// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
	/// <inheritdoc cref="Start"/>
	public static ToolResult Run(string program, IReadOnlyList<string> arguments, string workingDirectory, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		using ToolProcess tool = Start(program, arguments, workingDirectory);
		while (!tool.WaitForExit(CancelInterval))
		{
			if (token.IsCancellationRequested)
			{
				tool.End();
				token.ThrowIfCancellationRequested();
			}
		}
		return tool.Result;
	}

	/// <summary>
	/// The process id.
	/// </summary>
	public int Id { get; }

	/// <summary>
	/// The exit code and the output.
	/// </summary>
	/// <exception cref="InvalidOperationException">The program still runs.</exception>
	public ToolResult Result
	{
		get
		{
			if (!process.HasExited)
			{
				throw new InvalidOperationException("The program still runs.");
			}
			reading.Wait(OutputTime);
			lock (output)
			{
				return new ToolResult(process.ExitCode, output.ToString());
			}
		}
	}

	/// <summary>
	/// Waits until the program has ended.
	/// </summary>
	/// <param name="time">How long to wait at most.</param>
	/// <returns>Whether it has ended.</returns>
	public bool WaitForExit(TimeSpan time)
	{
		return process.WaitForExit(time);
	}

	/// <summary>
	/// Ends the program and everything that it started. This does nothing if it is over.
	/// </summary>
	public void End()
	{
		try
		{
			if (!process.HasExited)
			{
				process.Kill(true);
				process.WaitForExit(EndTime);
				// The children are told to end, but only their output shows when that has happened.
				reading.Wait(OutputTime);
			}
		}
		catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
		{
			// It ended by itself in this moment, or the system does not let go of one of its children.
			Logger.Verbose(LogCategory.Export, $"Program {Id} could not be ended completely: {exception.Message}");
		}
	}

	/// <summary>
	/// Ends the program if it still runs.
	/// </summary>
	public void Dispose()
	{
		if (!disposed)
		{
			disposed = true;
			End();
			process.Dispose();
		}
	}

	private static bool IsRuntimeVariable(string name)
	{
		return RuntimeVariables.Any(start => name.StartsWith(start, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// Reads on a thread of its own, because a program stops when nobody takes its output.
	/// </summary>
	private Task StartReading(StreamReader reader)
	{
		return Task.Factory.StartNew(() => Read(reader), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
	}

	private void Read(StreamReader reader)
	{
		try
		{
			while (reader.ReadLine() is { } line)
			{
				lock (output)
				{
					output.Append(line).Append('\n');
				}
			}
		}
		catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
		{
			// The program was ended and closed while a child of it still had the output open.
		}
	}
}
