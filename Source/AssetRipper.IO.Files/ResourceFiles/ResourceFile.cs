using AssetRipper.IO.Files.Streams.Smart;

namespace AssetRipper.IO.Files.ResourceFiles;

public sealed class ResourceFile : FileBase
{
	public ResourceFile(SmartStream stream, string filePath, string name)
	{
		Stream = stream.CreateReference();
		FilePath = filePath;
		Name = name;
	}

	public ResourceFile(byte[] data, string filePath, string name, bool writable = true)
	{
		Stream = SmartStream.CreateMemory(data, 0, data.Length, writable);
		FilePath = filePath;
		Name = name;
	}

	public ResourceFile(string filePath, string name, FileSystem fileSystem)
	{
		Stream = SmartStream.OpenReadMulti(filePath, fileSystem);
		FilePath = filePath;
		Name = name;
	}

	public bool IsDefaultResourceFile() => IsDefaultResourceFile(Name);

	public static bool IsDefaultResourceFile(string fileName)
	{
		string extension = Path.GetExtension(fileName).ToLowerInvariant();
		return extension is ResourceFileExtension or StreamingFileExtension;
	}

	public override string ToString() => Name;

	protected override void Dispose(bool disposing)
	{
		base.Dispose(disposing);
		Stream.Dispose();
	}

	public override void Read(SmartStream stream)
	{
		throw new NotSupportedException();
	}

	public override void Write(Stream stream)
	{
		Stream.CopyTo(stream);
	}

	public override byte[] ToByteArray()
	{
		lock (Stream)
		{
			return Stream.ToArray();
		}
	}

	/// <summary>
	/// Reads a part of the file. Several threads can do this at the same time.
	/// </summary>
	/// <remarks>
	/// The stream has only one position, so another reader would move it between setting it and reading.
	/// </remarks>
	/// <param name="offset">Where the part begins.</param>
	/// <param name="destination">Gets the bytes. Its length is the length of the part.</param>
	/// <exception cref="EndOfStreamException">The file ends before the part does.</exception>
	public void ReadAt(long offset, Span<byte> destination)
	{
		lock (Stream)
		{
			Stream.Position = offset;
			Stream.ReadExactly(destination);
		}
	}

	public SmartStream Stream { get; }

	public const string ResourceFileExtension = ".resource";
	public const string StreamingFileExtension = ".ress";
}
