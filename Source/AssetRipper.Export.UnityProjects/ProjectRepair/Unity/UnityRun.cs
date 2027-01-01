using AssetRipper.Import.Logging;
using System.ComponentModel;
using System.Diagnostics;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// Starts Unity with a <see cref="ShadowProject"/>, watches it, and ends it as soon as its answer is known.
/// </summary>
/// <param name="program">The path of Unity.</param>
/// <param name="shadow">The project, which is written already.</param>
/// <param name="times">How patient it is.</param>
internal sealed class UnityRun(string program, ShadowProject shadow, UnityRunTimes times)
{
	/// <summary>
	/// A program that waits still uses a little of the processor. This is the part of one core that counts as work.
	/// </summary>
	private const double WorkingShare = 0.05;

	/// <summary>
	/// The program that talks to Android devices.
	/// </summary>
	private const string DeviceBridge = "adb";

	/// <summary>
	/// All editors of a person use the same one, which the first of them starts. It ends when nobody needs it any more.
	/// </summary>
	private const string LicensingClient = "Unity.Licensing.Client";

	/// <summary>
	/// The program that changes compiled assemblies. It serves one project, waits for more work after Unity has ended, and is not always a
	/// child of Unity: with 6000.5.3f1, it was left behind although a job object watched all children.
	/// </summary>
	private const string PostProcessor = "Unity.ILPP.Runner";

	/// <summary>
	/// Where <see cref="PostProcessor"/> writes its process id, inside of the copy that nobody else opens.
	/// </summary>
	private string PostProcessorIdPath => Path.Join(shadow.Folder, "Library", "ilpp.pid");

	/// <summary>
	/// The log of Unity, inside of the copy.
	/// </summary>
	private string LogPath => Path.Join(shadow.Folder, "Logs", "ProjectRepair.log");

	/// <summary>
	/// Lets Unity compile the scripts.
	/// </summary>
	/// <param name="assemblies">The assemblies that have to be built.</param>
	/// <param name="token">Ends Unity.</param>
	/// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled. Unity has ended then.</exception>
	public UnityProofResult Run(IReadOnlyCollection<string> assemblies, CancellationToken token)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
		File.Delete(LogPath);
		string[] arguments = ["-batchmode", "-nographics", "-quit", "-projectPath", shadow.Folder, "-logFile", LogPath];
		using ToolProcess unity = ToolProcess.Start(program, arguments, shadow.Folder);
		using ChildProcesses? children = Watch(unity.Id);
		try
		{
			return Wait(unity, children, assemblies, token);
		}
		finally
		{
			AddPostProcessor(children);
		}
	}

	private UnityProofResult Wait(ToolProcess unity, ChildProcesses? children, IReadOnlyCollection<string> assemblies, CancellationToken token)
	{
		LogFile log = new(LogPath);
		UnityLogReader reader = new(shadow.Folder);
		Stopwatch total = Stopwatch.StartNew();
		Stopwatch sinceProcesses = Stopwatch.StartNew();
		Stopwatch sinceLine = Stopwatch.StartNew();
		Stopwatch sinceWork = Stopwatch.StartNew();
		Stopwatch sinceAnswer = new();
		while (true)
		{
			bool hasEnded = unity.WaitForExit(times.Interval);
			token.ThrowIfCancellationRequested();

			IReadOnlyList<string> lines = log.ReadLines(hasEnded);
			foreach (string line in lines)
			{
				reader.Read(line);
			}
			if (lines.Count > 0)
			{
				sinceLine.Restart();
				sinceWork.Restart();
			}
			if (hasEnded)
			{
				reader.Finish();
			}

			if (reader.HasCompiled)
			{
				sinceAnswer.Start();
			}
			if (hasEnded || sinceAnswer.Elapsed >= times.AfterCompilation)
			{
				List<string> missing = [.. assemblies.Where(assembly => !File.Exists(shadow.GetResultPath(assembly)))];
				if (reader.HasFailed)
				{
					return new UnityProofResult(UnityProofState.Refused, null, reader.Errors, reader.Refusals, shadow.Folder);
				}
				if (reader.HasCompiled && missing.Count == 0)
				{
					return new UnityProofResult(UnityProofState.Accepted, null, [], [], shadow.Folder);
				}
				if (hasEnded)
				{
					return CouldNotCheck(reader.HasCompiled
						? $"Unity compiled the scripts, but {string.Join(", ", missing)} {(missing.Count == 1 ? "is" : "are")} missing."
						: $"Unity ended before it compiled the scripts: {reader.Problem ?? reader.LastLine ?? "its log is empty."}");
				}
			}

			if (sinceProcesses.Elapsed >= times.ProcessInterval)
			{
				if (children?.Update() is { } used && used > sinceProcesses.Elapsed * WorkingShare)
				{
					sinceWork.Restart();
				}
				sinceProcesses.Restart();
				if (OperatingSystem.IsWindows() && sinceLine.Elapsed >= times.DeviceBridge && children?.End(DeviceBridge) > 0)
				{
					Logger.Info(LogCategory.Export, "Unity was waiting for the program that talks to Android devices, so that program was ended.");
				}
			}
			if (sinceWork.Elapsed >= times.Silence)
			{
				return CouldNotCheck($"Unity did nothing for {times.Silence.TotalMinutes:0} minutes. The last line of its log: {reader.Problem ?? reader.LastLine ?? "none"}");
			}
			if (total.Elapsed >= times.Total)
			{
				return CouldNotCheck($"Unity was not done after {times.Total.TotalMinutes:0} minutes. The last line of its log: {reader.Problem ?? reader.LastLine ?? "none"}");
			}
		}
	}

	private UnityProofResult CouldNotCheck(string message)
	{
		return new UnityProofResult(UnityProofState.CouldNotCheck, message, [], [], shadow.Folder);
	}

	private void AddPostProcessor(ChildProcesses? children)
	{
		try
		{
			if (children is not null && File.Exists(PostProcessorIdPath) && int.TryParse(File.ReadAllText(PostProcessorIdPath), out int id))
			{
				children.Add(id, PostProcessor);
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			Logger.Verbose(LogCategory.Export, $"The id of {PostProcessor} could not be read: {exception.Message}");
		}
	}

	private static ChildProcesses? Watch(int id)
	{
		try
		{
			return new ChildProcesses(id, LicensingClient);
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
		{
			// Most likely, it has ended already.
			Logger.Verbose(LogCategory.Export, $"The programs that Unity starts cannot be watched: {exception.Message}");
			return null;
		}
	}
}
