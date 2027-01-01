using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.IO.Files.Streams.Smart;

namespace AssetRipper.IO.Files.Tests;

/// <summary>
/// Two readers of one file at the same time. The second one comes when the first one has set the position and has not read yet.
/// </summary>
public class ResourceFileThreadTests
{
	private const int Length = 200;

	[Test]
	public async Task ReadingAPartGivesThatPart()
	{
		byte[] first = new byte[4];
		byte[] second = new byte[4];

		Interrupt(file => file.ReadAt(10, first), file => file.ReadAt(100, second));

		using (Assert.Multiple())
		{
			await Assert.That(first.SequenceEqual(new byte[] { 10, 11, 12, 13 })).IsTrue();
			await Assert.That(second.SequenceEqual(new byte[] { 100, 101, 102, 103 })).IsTrue();
		}
	}

	[Test]
	public async Task ReadingEverythingGivesEverything()
	{
		byte[] first = [];
		byte[] second = new byte[4];

		Interrupt(file => first = file.ToByteArray(), file => file.ReadAt(100, second));

		using (Assert.Multiple())
		{
			await Assert.That(first.SequenceEqual(CreateData())).IsTrue();
			await Assert.That(second.SequenceEqual(new byte[] { 100, 101, 102, 103 })).IsTrue();
		}
	}

	[Test]
	public async Task APartBehindTheEndIsAnError()
	{
		using ResourceFile file = new(CreateData(), "level0.resS", "level0.resS");

		await Assert.That(() => file.ReadAt(Length - 2, new byte[4])).Throws<EndOfStreamException>();
	}

	/// <summary>
	/// Starts <paramref name="second"/> in the middle of <paramref name="first"/>, which goes on when the second one is over or has to wait.
	/// </summary>
	private static void Interrupt(Action<ResourceFile> first, Action<ResourceFile> second)
	{
		InterruptedStream stream = new(CreateData());
		using ResourceFile file = new(SmartStream.OpenRead("level0.resS", new SingleFileSystem(stream)), "level0.resS", "level0.resS");
		Thread thread = new(() => second(file));
		thread.IsBackground = true;
		stream.Interruption = () =>
		{
			thread.Start();
			WaitUntilDoneOrBlocked(thread);
		};
		first(file);
		thread.Join();
	}

	private static void WaitUntilDoneOrBlocked(Thread thread)
	{
		// Only a thread that waits for a lock stays in this state.
		int blocked = 0;
		while (blocked < 20 && !thread.Join(5))
		{
			blocked = thread.ThreadState.HasFlag(ThreadState.WaitSleepJoin) ? blocked + 1 : 0;
		}
	}

	/// <summary>
	/// Every byte is its own place.
	/// </summary>
	private static byte[] CreateData()
	{
		return Enumerable.Range(0, Length).Select(i => (byte)i).ToArray();
	}

	/// <summary>
	/// Runs <see cref="Interruption"/> once, right after the next change of the position.
	/// </summary>
	private sealed class InterruptedStream(byte[] data) : Stream
	{
		private readonly MemoryStream stream = new(data);

		public Action? Interruption { get; set; }

		public override long Position
		{
			get => stream.Position;
			set
			{
				stream.Position = value;
				Action? interruption = Interruption;
				Interruption = null;
				interruption?.Invoke();
			}
		}

		public override long Length => stream.Length;
		public override bool CanRead => true;
		public override bool CanSeek => true;
		public override bool CanWrite => false;

		public override int Read(byte[] buffer, int offset, int count)
		{
			return stream.Read(buffer, offset, count);
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			throw new NotSupportedException();
		}

		public override void SetLength(long value)
		{
			throw new NotSupportedException();
		}

		public override void Write(byte[] buffer, int offset, int count)
		{
			throw new NotSupportedException();
		}

		public override void Flush()
		{
		}
	}

	/// <summary>
	/// A file system in which every file is the same stream.
	/// </summary>
	private sealed class SingleFileSystem : FileSystem
	{
		public SingleFileSystem(Stream stream)
		{
			File = new Files(this, stream);
			Directory = new Directories(this);
			Path = new Paths(this);
		}

		public override FileImplementation File { get; }
		public override DirectoryImplementation Directory { get; }
		public override PathImplementation Path { get; }
		public override string TemporaryDirectory { get; set; } = "/temp";

		private sealed class Files(SingleFileSystem fileSystem, Stream stream) : FileImplementation(fileSystem)
		{
			public override Stream OpenRead(string path)
			{
				return stream;
			}
		}

		private sealed class Directories(SingleFileSystem fileSystem) : DirectoryImplementation(fileSystem);

		private sealed class Paths(SingleFileSystem fileSystem) : PathImplementation(fileSystem);
	}
}
