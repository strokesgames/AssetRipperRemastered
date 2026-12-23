using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Functions that a test puts into the image of a game, and the unwind information about them.
/// </summary>
internal sealed class AddedFunctions : IUnwindTable
{
	private const int FunctionSize = 0x100;
	private readonly SyntheticImage image = new(NativePlatform.Windows, 0x180000000);
	private readonly Dictionary<ulong, UnwindEntry> entries = [];

	/// <summary>
	/// Gives the functions to a harness.
	/// </summary>
	public AddedFunctions(LifterHarness harness)
	{
		harness.Services = harness.Services with { Image = image };
		harness.UnwindTable = this;
	}

	/// <summary>
	/// Adds a function or replaces it.
	/// </summary>
	public void Add(ulong address, Action<Assembler> assemble, bool hasHandler = false)
	{
		Assembler assembler = new(64);
		assemble(assembler);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), address);
		byte[] bytes = new byte[FunctionSize];
		bytes.AsSpan().Fill(0xCC);
		stream.ToArray().CopyTo(bytes, 0);
		image.Replace(address, bytes);
		entries[address] = new UnwindEntry([new CodeRange(address, FunctionSize)], hasHandler);
	}

	/// <summary>
	/// Adds constant data.
	/// </summary>
	public void AddData(ulong address, byte[] bytes)
	{
		image.Add(address, bytes);
	}

	/// <inheritdoc/>
	public UnwindLookup Find(ulong address, out UnwindEntry? entry)
	{
		return entries.TryGetValue(address, out entry) ? UnwindLookup.Found : UnwindLookup.Missing;
	}
}
