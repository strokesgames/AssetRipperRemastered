using AssetRipper.Assets;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderKernel;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgramParameters;

namespace AssetRipper.Import.Tests.AssetCreation;

/// <summary>
/// Shaders of Unity 7 players, which have a few fields more and less than the newest known layout.
/// </summary>
internal class Unity7ShaderLayoutTests
{
	private static readonly UnityVersion Unity7 = UnityVersion.Parse("7000.0.0a23");
	private static readonly UnityVersion Unity6000_7 = UnityVersion.Parse("6000.7.0a4");

	[Test]
	public async Task ShaderKeepsItsSubShadersAndRegisters()
	{
		IUnityObjectBase asset = Unity7AssetReader.Read(ClassIDType.Shader, Unity7, Unity7ShaderFixtures.Shader);

		await Assert.That(asset).IsAssignableTo<IShader>();
		IShader shader = (IShader)asset;
		ISerializedPass pass = shader.ParsedForm!.SubShaders[0].Passes[0];
		Dictionary<int, string> names = [];
		foreach ((Utf8String name, int index) in pass.NameIndices)
		{
			names.Add(index, name.String);
		}
		ISerializedProgramParameters parameters = pass.ProgFragment.CommonParameters!;
		using (Assert.Multiple())
		{
			await Assert.That(shader.ParsedForm.Name.String).IsEqualTo("U66/Tiny");
			await Assert.That(shader.ParsedForm.SubShaders.Select(s => s.LOD).ToArray()).IsEquivalentTo([123, 45]).Because("the field after it was left out");
			await Assert.That(parameters.TextureParams.Select(t => $"{names[t.NameIndex]} {t.Binding!.Slot} {unchecked((int)t.SamplerBinding!.Slot)}").ToArray())
				.IsEquivalentTo(["_First 0 -1", "_Second 1 0"]);
			await Assert.That(parameters.ConstantBufferBindings.Select(b => $"{names[b.NameIndex]} {b.Binding!.Slot}").ToArray()).IsEquivalentTo(["Tint 0"]);
			await Assert.That(shader.CompressedBlob!.Length).IsGreaterThan(0);
		}
	}

	[Test]
	public async Task ComputeShaderKeepsItsRegisters()
	{
		IUnityObjectBase asset = Unity7AssetReader.Read(ClassIDType.ComputeShader, Unity7, Unity7ShaderFixtures.ComputeShader);

		await Assert.That(asset).IsAssignableTo<IComputeShader>();
		IComputeShaderKernel kernel = ((IComputeShader)asset).Variants![0].KernelParents![0].UniqueVariants![0];
		using (Assert.Multiple())
		{
			await Assert.That(asset.GetBestName()).IsEqualTo("Tiny");
			await Assert.That(kernel.Textures.Select(r => $"{r.Name_R_Utf8String} {r.Binding!.Slot}").ToArray()).IsEquivalentTo(["_Source 0"]);
			await Assert.That(kernel.InBuffers.Select(r => $"{r.Name_R_Utf8String} {r.Binding!.Slot}").ToArray()).IsEquivalentTo(["_Input 1"]);
			await Assert.That(kernel.OutBuffers.Select(r => $"{r.Name_R_Utf8String} {r.Binding!.Slot}").ToArray()).IsEquivalentTo(["_First 0", "_Output 1"]);
			await Assert.That(kernel.Code.Length).IsGreaterThan(0);
		}
	}

	[Test]
	public async Task ShaderWithAnotherLayoutStaysUnreadable()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Unity7AssetReader.Read(ClassIDType.Shader, Unity7, [.. Unity7ShaderFixtures.Shader, 1, 2, 3, 4])).IsTypeOf<UnreadableObject>().Because("4 bytes are left");
			await Assert.That(Unity7AssetReader.Read(ClassIDType.Shader, Unity7, Unity7ShaderFixtures.Shader[..^8])).IsTypeOf<UnreadableObject>().Because("8 bytes are missing");
			await Assert.That(Unity7AssetReader.Read(ClassIDType.ComputeShader, Unity7, [.. Unity7ShaderFixtures.ComputeShader, 1, 2, 3, 4])).IsTypeOf<UnreadableObject>();
		}
	}

	[Test]
	public async Task EarlierVersionsDoNotUseTheLayout()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Unity7AssetReader.Read(ClassIDType.Shader, Unity6000_7, Unity7ShaderFixtures.Shader)).IsTypeOf<UnreadableObject>();
			await Assert.That(Unity7AssetReader.Read(ClassIDType.ComputeShader, Unity6000_7, Unity7ShaderFixtures.ComputeShader)).IsTypeOf<UnreadableObject>();
		}
	}
}
