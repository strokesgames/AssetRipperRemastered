using System.Text;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// Reads the new lines of a file that another program still writes.
/// </summary>
internal sealed class LogFile(string path)
{
	private readonly List<byte> unfinished = [];
	private long position;

	/// <summary>
	/// Reads the lines that were finished since the last call.
	/// </summary>
	/// <param name="isOver">Whether the program has ended, so that a last line without an end counts too.</param>
	public IReadOnlyList<string> ReadLines(bool isOver)
	{
		try
		{
			ReadNewBytes();
		}
		catch (IOException)
		{
			// The file does not exist yet, or the program does not share it in this moment. The next call reads it.
		}

		int end = isOver ? unfinished.Count : unfinished.LastIndexOf((byte)'\n') + 1;
		if (end == 0)
		{
			return [];
		}
		byte[] finished = [.. unfinished.Take(end)];
		string text = Encoding.UTF8.GetString(finished);
		unfinished.RemoveRange(0, end);
		return [.. text.TrimEnd('\n').Split('\n').Select(line => line.TrimEnd('\r'))];
	}

	private void ReadNewBytes()
	{
		using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		stream.Position = position;
		byte[] buffer = new byte[1 << 16];
		int count;
		while ((count = stream.Read(buffer)) > 0)
		{
			unfinished.AddRange(buffer.AsSpan(0, count));
			position += count;
		}
	}
}
