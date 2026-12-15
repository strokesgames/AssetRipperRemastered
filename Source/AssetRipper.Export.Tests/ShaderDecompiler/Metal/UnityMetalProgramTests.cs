using AssetRipper.ShaderDecompiler.Metal;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for reading Unity's Metal program header.
/// </summary>
internal class UnityMetalProgramTests
{
	[Test]
	public async Task HeaderGivesTheEntryPointAndTheSource()
	{
		byte[] data = MetalTranslation.CreateProgramData("xlatMtlMain", MetalTranslation.Header + "struct A { float x; };\n");

		UnityMetalProgram program = UnityMetalProgram.Read(data);

		using (Assert.Multiple())
		{
			await Assert.That(program.EntryPoint).IsEqualTo("xlatMtlMain");
			await Assert.That(program.Source).StartsWith("#include <metal_stdlib>");
			await Assert.That(program.Source).EndsWith("struct A { float x; };\n");
		}
	}

	[Test]
	public async Task DataWithoutHeaderIsReadAsSource()
	{
		UnityMetalProgram program = UnityMetalProgram.Read(Encoding.UTF8.GetBytes(MetalTranslation.Header));

		using (Assert.Multiple())
		{
			await Assert.That(program.EntryPoint).IsEqualTo("xlatMtlMain");
			await Assert.That(program.Source).IsEqualTo(MetalTranslation.Header);
		}
	}

	[Test]
	public async Task CompiledLibrariesAreRejected()
	{
		List<byte> data = [.. MetalTranslation.CreateProgramData("xlatMtlMain", string.Empty)];
		data.RemoveRange(data.Count - 1, 1);
		data.AddRange(Encoding.ASCII.GetBytes("MTLB"));
		data.AddRange(new byte[16]);

		await Assert.That(() => UnityMetalProgram.Read([.. data])).Throws<MetalProgramException>();
	}

	[Test]
	public async Task EmptyDataIsRejected()
	{
		await Assert.That(() => UnityMetalProgram.Read([])).Throws<MetalProgramException>();
	}
}
