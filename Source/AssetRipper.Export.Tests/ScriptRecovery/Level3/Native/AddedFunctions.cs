using AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;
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
	private readonly SyntheticImage image;
	private readonly Dictionary<ulong, UnwindEntry> entries = [];

	/// <summary>
	/// Gives the functions to a harness.
	/// </summary>
	public AddedFunctions(LifterHarness harness)
	{
		image = new SyntheticImage(harness.Binary.Platform, 0x180000000);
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
		Add(address, stream.ToArray(), hasHandler);
	}

	/// <summary>
	/// Adds a function in ARM64 code or replaces it.
	/// </summary>
	public void AddArm64(ulong address, Action<Arm64Assembler> assemble)
	{
		Arm64Assembler assembler = new(address);
		assemble(assembler);
		Add(address, assembler.ToArray(), false);
	}

	private void Add(ulong address, byte[] code, bool hasHandler)
	{
		byte[] bytes = new byte[FunctionSize];
		bytes.AsSpan().Fill(0xCC);
		code.CopyTo(bytes, 0);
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
