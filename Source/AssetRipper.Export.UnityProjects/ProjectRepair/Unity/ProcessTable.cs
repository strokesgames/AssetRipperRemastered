using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// Says which program started which other one. .NET knows it, but does not tell.
/// </summary>
internal static class ProcessTable
{
	private const uint SnapshotOfProcesses = 2;

	/// <summary>
	/// The size of <c>PROCESSENTRY32W</c> on a system with 64 bits, and where its numbers are.
	/// </summary>
	private const int EntrySize = 568;
	private const int IdOffset = 8;
	private const int ParentIdOffset = 32;

	/// <summary>
	/// Reads the ids of all running programs with the id of the program that started them.
	/// </summary>
	/// <remarks>
	/// When a parent is over, its children get another one, but on Windows they keep its id, which a new program can have then.
	/// </remarks>
	public static IReadOnlyList<(int Id, int ParentId)> Read()
	{
		if (OperatingSystem.IsWindows())
		{
			return ReadWindows();
		}
		return Directory.Exists("/proc/self") ? ReadLinux() : ReadUnix();
	}

	[SupportedOSPlatform("windows")]
	private static List<(int Id, int ParentId)> ReadWindows()
	{
		List<(int Id, int ParentId)> processes = [];
		nint snapshot = CreateToolhelp32Snapshot(SnapshotOfProcesses, 0);
		if (snapshot == -1)
		{
			return processes;
		}
		byte[] entry = new byte[EntrySize];
		BitConverter.TryWriteBytes(entry, EntrySize);
		for (int found = Process32FirstW(snapshot, entry); found != 0; found = Process32NextW(snapshot, entry))
		{
			processes.Add((BitConverter.ToInt32(entry, IdOffset), BitConverter.ToInt32(entry, ParentIdOffset)));
		}
		_ = CloseHandle(snapshot);
		return processes;
	}

	/// <summary>
	/// <c>/proc/12/stat</c> is <c>12 (name) S 1 ...</c>, and the name can have spaces and brackets.
	/// </summary>
	private static List<(int Id, int ParentId)> ReadLinux()
	{
		List<(int Id, int ParentId)> processes = [];
		foreach (string folder in Directory.EnumerateDirectories("/proc"))
		{
			if (!TryParse(Path.GetFileName(folder), out int id))
			{
				continue;
			}
			try
			{
				string status = File.ReadAllText(Path.Join(folder, "stat"));
				string[] fields = status[(status.LastIndexOf(')') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
				if (fields.Length > 1 && TryParse(fields[1], out int parentId))
				{
					processes.Add((id, parentId));
				}
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				// It has ended in this moment.
			}
		}
		return processes;
	}

	/// <summary>
	/// macOS has no such files, but the program <c>ps</c>.
	/// </summary>
	private static List<(int Id, int ParentId)> ReadUnix()
	{
		List<(int Id, int ParentId)> processes = [];
		foreach (string line in ToolProcess.Run("/bin/ps", ["-axo", "pid=,ppid="], "/", CancellationToken.None).Output.Split('\n'))
		{
			string[] fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			if (fields.Length == 2 && TryParse(fields[0], out int id) && TryParse(fields[1], out int parentId))
			{
				processes.Add((id, parentId));
			}
		}
		return processes;
	}

	private static bool TryParse(string text, out int id)
	{
		return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id);
	}

	// Generated code for these calls needs a project that allows unsafe code. All arguments have the same form in Windows, so there is nothing to generate.
#pragma warning disable SYSLIB1054
	[DllImport("kernel32.dll", ExactSpelling = true)]
	private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);

	[DllImport("kernel32.dll", ExactSpelling = true)]
	private static extern int Process32FirstW(nint snapshot, [In, Out] byte[] entry);

	[DllImport("kernel32.dll", ExactSpelling = true)]
	private static extern int Process32NextW(nint snapshot, [In, Out] byte[] entry);

	[DllImport("kernel32.dll", ExactSpelling = true)]
	private static extern int CloseHandle(nint handle);
#pragma warning restore SYSLIB1054
}
