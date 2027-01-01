using AssetRipper.Import.Logging;
using System.ComponentModel;
using System.Diagnostics;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// A program that the repair started, with everything that it started itself. Disposing this ends all of them.
/// </summary>
/// <remarks>
/// A child can live longer than its parent, and then nothing connects the two any more. On Windows, a job object still knows it. On other
/// systems, this looks at the running programs again and again and remembers what belongs to the program. A name alone never decides: the
/// person can use the same programs.
/// </remarks>
internal sealed class ChildProcesses : IDisposable
{
	/// <summary>
	/// Something can start while the others are ended.
	/// </summary>
	private const int EndRounds = 5;

	/// <summary>
	/// The console of a program on Windows, which ends with it. A shared program would lose its console.
	/// </summary>
	private const string ConsoleHost = "conhost";

	private static readonly TimeSpan EndTime = TimeSpan.FromSeconds(10);

	private readonly Dictionary<int, Child> children = [];
	private readonly int rootId;
	private readonly IReadOnlyList<string> shared;
	private readonly ProcessJob? job;

	/// <param name="rootId">The id of the program.</param>
	/// <param name="shared">The names of programs that go on in the end, because programs of the person can use them too.</param>
	/// <exception cref="ArgumentException">The program is over.</exception>
	/// <exception cref="InvalidOperationException">The program is over.</exception>
	/// <exception cref="Win32Exception">The program is over, or the system does not allow to watch it.</exception>
	public ChildProcesses(int rootId, params IReadOnlyList<string> shared)
	{
		this.rootId = rootId;
		this.shared = shared;
		using Process root = Process.GetProcessById(rootId);
		children.Add(rootId, new Child(root.StartTime));
		if (OperatingSystem.IsWindows())
		{
			job = new ProcessJob(root);
			// On a busy computer, it can have started others before it was in the job. Those can start more until they are in it too.
			while (FollowParents(ProcessTable.Read()) is { Count: > 0 } early)
			{
				foreach (int id in early)
				{
					using Process? process = Open(id);
					if (process is not null)
					{
						job.Add(process);
					}
				}
			}
		}
	}

	/// <summary>
	/// The names of the programs that still run, the first one included.
	/// </summary>
	public IReadOnlyList<string> Names
	{
		get
		{
			List<string> names = [];
			foreach (int id in children.Keys)
			{
				if (Open(id) is { } process)
				{
					using (process)
					{
						names.Add(process.ProcessName);
					}
				}
			}
			return names;
		}
	}

	/// <summary>
	/// Looks for new children.
	/// </summary>
	/// <returns>The processor time that all of them used since the last call.</returns>
	public TimeSpan Update()
	{
		if (OperatingSystem.IsWindows())
		{
			foreach (int id in job!.GetProcesses())
			{
				if (!children.ContainsKey(id) && GetStart(id) is { } start)
				{
					children.Add(id, new Child(start));
				}
			}
		}
		else
		{
			FollowParents(ProcessTable.Read());
		}

		TimeSpan used = TimeSpan.Zero;
		foreach ((int id, Child child) in children)
		{
			if (Open(id) is { } process)
			{
				using (process)
				{
					TimeSpan time = GetProcessorTime(process) ?? child.ProcessorTime;
					used += time - child.ProcessorTime;
					child.ProcessorTime = time;
				}
			}
		}
		return used;
	}

	/// <summary>
	/// Adds a program that belongs to the first one for sure, but is not known as its child.
	/// </summary>
	/// <param name="id">The id. Another program can have it by now, so the other conditions have to fit too.</param>
	/// <param name="name">The name without an extension.</param>
	/// <returns>Whether a program with this id and name runs that is not older than the first one.</returns>
	public bool Add(int id, string name)
	{
		if (children.ContainsKey(id))
		{
			return true;
		}
		try
		{
			using Process process = Process.GetProcessById(id);
			DateTime start = process.StartTime;
			if (start < children[rootId].Start || !string.Equals(process.ProcessName, name, StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			children.Add(id, new Child(start));
			return true;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
		{
			return false;
		}
	}

	/// <summary>
	/// Ends the programs with a name that still run.
	/// </summary>
	/// <param name="name">The name without an extension.</param>
	/// <returns>How many were ended.</returns>
	public int End(string name)
	{
		return End(processName => string.Equals(processName, name, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// Ends everything that still runs, except for the shared programs. Some programs that Unity starts, such as the compiler, wait for more
	/// work after Unity has ended.
	/// </summary>
	public void Dispose()
	{
		for (int round = 0; round < EndRounds; round++)
		{
			Update();
			if (End(name => !IsShared(name) && !IsConsole(name)) == 0)
			{
				break;
			}
		}
		if (OperatingSystem.IsWindows())
		{
			if (Names.Any(IsShared))
			{
				job!.Release();
				job.Dispose();
				return;
			}
			job!.Dispose();
			// Windows ends the consoles now. Until they are gone, the folder that the programs ran in can be in use.
			foreach (int id in children.Keys)
			{
				using Process? process = Open(id);
				process?.WaitForExit(EndTime);
			}
		}
	}

	private bool IsShared(string name)
	{
		return shared.Contains(name, StringComparer.OrdinalIgnoreCase);
	}

	private static bool IsConsole(string name)
	{
		return string.Equals(name, ConsoleHost, StringComparison.OrdinalIgnoreCase);
	}

	private int End(Func<string, bool> isMeant)
	{
		int ended = 0;
		// The first one starts the others, so it goes first.
		foreach (int id in children.Keys.OrderBy(id => id == rootId ? 0 : 1).ToList())
		{
			if (Open(id) is not { } process)
			{
				continue;
			}
			using (process)
			{
				try
				{
					string processName = process.ProcessName;
					if (isMeant.Invoke(processName))
					{
						process.Kill();
						process.WaitForExit(EndTime);
						ended++;
						Logger.Verbose(LogCategory.Export, $"Ended {processName} ({id}).");
					}
				}
				catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
				{
					Logger.Verbose(LogCategory.Export, $"Program {id} could not be ended: {exception.Message}");
				}
			}
		}
		return ended;
	}

	/// <returns>The new ones.</returns>
	private List<int> FollowParents(IReadOnlyList<(int Id, int ParentId)> processes)
	{
		List<int> all = [];
		bool found;
		do
		{
			found = false;
			foreach ((int id, int parentId) in processes)
			{
				if (!children.ContainsKey(id) && children.TryGetValue(parentId, out Child? parent) && GetStart(id) is { } start && start >= parent.Start)
				{
					children.Add(id, new Child(start));
					all.Add(id);
					found = true;
				}
			}
		}
		while (found);
		return all;
	}

	/// <summary>
	/// Opens a program if it still runs and is the one that was seen.
	/// </summary>
	private Process? Open(int id)
	{
		Process? process = null;
		try
		{
			process = Process.GetProcessById(id);
			if (!process.HasExited && process.StartTime == children[id].Start)
			{
				return process;
			}
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
		{
			// It is over, or it is another program that belongs to somebody else.
		}
		process?.Dispose();
		return null;
	}

	private static DateTime? GetStart(int id)
	{
		try
		{
			using Process process = Process.GetProcessById(id);
			return process.StartTime;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
		{
			return null;
		}
	}

	private static TimeSpan? GetProcessorTime(Process process)
	{
		try
		{
			return process.TotalProcessorTime;
		}
		catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
		{
			return null;
		}
	}

	private sealed class Child(DateTime start)
	{
		public DateTime Start { get; } = start;
		public TimeSpan ProcessorTime { get; set; }
	}
}
