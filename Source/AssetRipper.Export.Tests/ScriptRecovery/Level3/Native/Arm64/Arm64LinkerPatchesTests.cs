using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Instructions that the linker has moved out of their functions.
/// </summary>
internal class Arm64LinkerPatchesTests
{
	private const ulong Function = 0x180020FF8;
	private const ulong Patch = 0x180090000;
	private const uint Load = 0xF9400400;
	private const uint Addition = 0x91002000;

	[Test]
	public async Task AMovedLoadBelongsToItsFunction()
	{
		SyntheticImage image = CreateImage(Load, Function + 8);
		FunctionReader reader = new(image, new SingleFunction(), EngineLimits.Default);
		StubReason? problem = reader.Read(Function, out MethodCode? code, out _);
		ControlFlowGraph graph = new(code!, EngineLimits.Default, _ => false, _ => false);

		using (Assert.Multiple())
		{
			await Assert.That(problem).IsNull();
			await Assert.That(code!.Ranges.ToArray()).IsEquivalentTo([new CodeRange(Function, 12), new CodeRange(Patch, 8)]);
			await Assert.That(graph.Blocks.SelectMany(b => b.Instructions).Select(i => i.IP).Order().ToArray()).IsEquivalentTo([Function, Function + 4, Function + 8, Patch, Patch + 4]);
		}
	}

	[Test]
	[Arguments(Load, Function + 4, "it jumps back to itself")]
	[Arguments(Load, Function + 12, "it jumps to another place")]
	[Arguments(Addition, Function + 8, "linkers only move loads and stores")]
	public async Task OtherCodeIsAnotherFunction(uint moved, ulong back, string reason)
	{
		await Assert.That(Find(CreateImage(moved, back))).IsEmpty().Because(reason);
	}

	private static CodeRange[] Find(SyntheticImage image)
	{
		byte[] bytes = new byte[12];
		image.TryRead(Function, bytes);
		return [.. Arm64LinkerPatches.Find(image, Function, bytes)];
	}

	private static SyntheticImage CreateImage(uint moved, ulong back)
	{
		SyntheticImage image = new(NativePlatform.Arm64, 0x180000000);
		image.Add(Function, new Arm64Assembler(Function).Page(0, 0x1800A0000).B(Patch).Ret().ToArray(), true);
		image.Add(Patch, new Arm64Assembler(Patch).Word(moved).B(back).ToArray(), true);
		return image;
	}

	private sealed class SingleFunction : IUnwindTable
	{
		public UnwindLookup Find(ulong address, out UnwindEntry? entry)
		{
			entry = address is >= Function and < Function + 12 ? new UnwindEntry([new CodeRange(Function, 12)], false) : null;
			return entry is null ? UnwindLookup.Missing : UnwindLookup.Found;
		}
	}
}
