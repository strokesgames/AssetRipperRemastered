using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// An image in the form that <see cref="PortableExecutableReader"/> and <see cref="ElfReader"/> give it.
/// </summary>
internal sealed class NativeImage : INativeImage, IImageSymbols
{
	private const int PointerSize = 8;

	private readonly ImageContent content;
	private readonly ImmutableArray<ImageSection> sections;
	private readonly ImmutableArray<CodeRange> loaderRanges;
	private readonly IReadOnlyDictionary<string, ulong> exports;
	private readonly IReadOnlyDictionary<ulong, string> imports;
	private readonly ulong[] pointers;

	/// <inheritdoc/>
	public NativePlatform Platform { get; }

	/// <inheritdoc/>
	public ulong BaseAddress { get; }

	/// <inheritdoc/>
	public CodeRange? UnwindTable { get; }

	/// <param name="platform">The platform.</param>
	/// <param name="baseAddress">The base address.</param>
	/// <param name="content">The bytes of the file, in which relocations to the image itself are already done.</param>
	/// <param name="sections">The parts that are loaded, in any order.</param>
	/// <param name="loaderRanges">The bytes that the loader writes and that are therefore not known, in any order.</param>
	/// <param name="exports">The exported functions by name.</param>
	/// <param name="imports">The names of imported functions by the address of the pointer to them.</param>
	/// <param name="unwindTable">The place of the unwind information.</param>
	/// <param name="pointers">The addresses of pointers to the image itself that nobody can change after the loader, in any order.</param>
	public NativeImage(NativePlatform platform, ulong baseAddress, ImageContent content, IEnumerable<ImageSection> sections, IEnumerable<CodeRange> loaderRanges,
		IReadOnlyDictionary<string, ulong> exports, IReadOnlyDictionary<ulong, string> imports, CodeRange? unwindTable, IEnumerable<ulong>? pointers = null)
	{
		Platform = platform;
		BaseAddress = baseAddress;
		this.content = content;
		this.sections = [.. sections.Where(s => s.Length > 0).OrderBy(s => s.Start)];
		this.loaderRanges = Merge(loaderRanges.Concat(imports.Keys.Select(a => new CodeRange(a, PointerSize))));
		this.exports = exports;
		this.imports = imports;
		UnwindTable = unwindTable;
		this.pointers = [.. pointers ?? []];
		Array.Sort(this.pointers);
	}

	/// <inheritdoc/>
	public bool TryRead(ulong address, Span<byte> destination)
	{
		if (!TryFindSection(address, destination.Length, out ImageSection section) || IsWrittenByLoader(address, destination.Length))
		{
			return false;
		}
		ReadOnlySpan<byte> bytes = content();
		ulong offset = section.FileOffset + (address - section.Start);
		if (offset + (ulong)destination.Length > (ulong)bytes.Length)
		{
			return false;
		}
		bytes.Slice((int)offset, destination.Length).CopyTo(destination);
		return true;
	}

	/// <inheritdoc/>
	public bool IsExecutable(ulong address)
	{
		return TryFindSection(address, 1, out ImageSection section) && section.IsExecutable;
	}

	/// <inheritdoc/>
	public bool IsReadOnly(ulong address, int length)
	{
		return TryFindSection(address, length, out ImageSection section) && !section.IsWritable && !IsWrittenByLoader(address, length);
	}

	/// <inheritdoc/>
	public bool TryReadPointer(ulong address, out ulong target)
	{
		target = 0;
		Span<byte> bytes = stackalloc byte[PointerSize];
		if (Array.BinarySearch(pointers, address) < 0 || !TryRead(address, bytes))
		{
			return false;
		}
		target = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
		return true;
	}

	/// <inheritdoc/>
	public ulong? FindExport(string name)
	{
		return exports.TryGetValue(name, out ulong address) ? address : null;
	}

	/// <inheritdoc/>
	public string? FindImport(ulong address)
	{
		return imports.GetValueOrDefault(address);
	}

	private bool TryFindSection(ulong address, int length, out ImageSection section)
	{
		foreach (ImageSection candidate in sections)
		{
			if (candidate.Contains(address, length))
			{
				section = candidate;
				return true;
			}
		}
		section = default;
		return false;
	}

	/// <summary>
	/// Sorts ranges and joins those that touch each other.
	/// </summary>
	private static ImmutableArray<CodeRange> Merge(IEnumerable<CodeRange> ranges)
	{
		ImmutableArray<CodeRange>.Builder result = ImmutableArray.CreateBuilder<CodeRange>();
		foreach (CodeRange range in ranges.OrderBy(r => r.Start))
		{
			if (result.Count > 0 && result[^1].End >= range.Start)
			{
				ulong end = ulong.Max(result[^1].End, range.End);
				result[^1] = new CodeRange(result[^1].Start, (uint)(end - result[^1].Start));
			}
			else
			{
				result.Add(range);
			}
		}
		return result.ToImmutable();
	}

	private bool IsWrittenByLoader(ulong address, int length)
	{
		// The ranges do not overlap, so only the last one that starts before the end can touch the bytes.
		ulong end = address + (ulong)length;
		int low = 0;
		int high = loaderRanges.Length;
		while (low < high)
		{
			int middle = (low + high) / 2;
			if (loaderRanges[middle].Start < end)
			{
				low = middle + 1;
			}
			else
			{
				high = middle;
			}
		}
		return low > 0 && loaderRanges[low - 1].End > address;
	}
}
