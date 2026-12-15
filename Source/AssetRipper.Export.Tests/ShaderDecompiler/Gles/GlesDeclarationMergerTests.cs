using AssetRipper.ShaderDecompiler.Gles;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for sharing resource declarations between variant branches.
/// </summary>
internal class GlesDeclarationMergerTests
{
	private static readonly HlslDeclaration Color = new(HlslDeclarationKind.Global, "_Color", "float4 _Color;", ["_Color"]);
	private static readonly HlslDeclaration ColorAsFloat3 = new(HlslDeclarationKind.Global, "_Color", "float3 _Color;", ["_Color"]);
	private static readonly HlslDeclaration Texture = new(HlslDeclarationKind.Texture, "_MainTex", "Texture2D _MainTex;", ["_MainTex"]);
	private static readonly HlslDeclaration Material = new(HlslDeclarationKind.ConstantBuffer, "UnityPerMaterial", "cbuffer UnityPerMaterial\n{\n\tfloat4 _Color;\n};", ["UnityPerMaterial", "_Color"]);

	[Test]
	public async Task DeclarationsEveryBranchAgreesOnAreShared()
	{
		List<HlslDeclaration> shared = GlesDeclarationMerger.Merge([[Texture, Color], [Color]], out List<List<HlslDeclaration>> perBranch);

		using (Assert.Multiple())
		{
			// Globals come before textures, whatever the branch order.
			await Assert.That(shared).IsEquivalentTo(new HlslDeclaration[] { Color, Texture });
			await Assert.That(shared[0]).IsEqualTo(Color);
			await Assert.That(perBranch.All(b => b.Count == 0)).IsTrue();
		}
	}

	[Test]
	public async Task DeclarationThatAnotherBranchWritesDifferentlyStaysInTheBranches()
	{
		List<HlslDeclaration> shared = GlesDeclarationMerger.Merge([[Color, Texture], [ColorAsFloat3]], out List<List<HlslDeclaration>> perBranch);

		using (Assert.Multiple())
		{
			await Assert.That(shared).IsEquivalentTo(new HlslDeclaration[] { Texture });
			await Assert.That(perBranch[0]).IsEquivalentTo(new HlslDeclaration[] { Color });
			await Assert.That(perBranch[1]).IsEquivalentTo(new HlslDeclaration[] { ColorAsFloat3 });
		}
	}

	[Test]
	public async Task LooseUniformThatAnotherBranchKeepsInABufferIsNotShared()
	{
		List<HlslDeclaration> shared = GlesDeclarationMerger.Merge([[Color], [Material]], out List<List<HlslDeclaration>> perBranch);

		using (Assert.Multiple())
		{
			await Assert.That(shared).IsEmpty();
			await Assert.That(perBranch[0]).IsEquivalentTo(new HlslDeclaration[] { Color });
			await Assert.That(perBranch[1]).IsEquivalentTo(new HlslDeclaration[] { Material });
		}
	}

	[Test]
	public async Task BufferIsOnlySharedWithTheStructTypeItUses()
	{
		HlslDeclaration typeA = new(HlslDeclarationKind.StructType, "Item", "struct Item\n{\n\tfloat4 a;\n};", ["Item"]);
		HlslDeclaration typeB = new(HlslDeclarationKind.StructType, "Item", "struct Item\n{\n\tfloat4 b;\n};", ["Item"]);
		HlslDeclaration buffer = new(HlslDeclarationKind.ConstantBuffer, "Items", "cbuffer Items\n{\n\tItem items[2];\n};", ["Items", "items"]);

		List<HlslDeclaration> shared = GlesDeclarationMerger.Merge([[typeA, buffer], [typeB, buffer]], out List<List<HlslDeclaration>> perBranch);

		using (Assert.Multiple())
		{
			await Assert.That(shared).IsEmpty();
			await Assert.That(perBranch[0]).IsEquivalentTo(new HlslDeclaration[] { typeA, buffer });
			await Assert.That(perBranch[1]).IsEquivalentTo(new HlslDeclaration[] { typeB, buffer });
		}
	}
}
