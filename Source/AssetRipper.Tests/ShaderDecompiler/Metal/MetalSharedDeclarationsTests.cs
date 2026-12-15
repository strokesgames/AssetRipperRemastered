using AssetRipper.ShaderDecompiler.Metal;

namespace AssetRipper.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for choosing the declarations a pass writes once for all its variant branches.
/// </summary>
internal class MetalSharedDeclarationsTests
{
	private static MetalDeclaration Buffer(string name, params string[] members)
	{
		return new MetalDeclaration(MetalDeclarationKind.ConstantBuffer, name, [$"cbuffer {name}", "{", .. members.Select(m => "\t" + m), "};"]);
	}

	private static MetalDeclaration Global(string declaration, string name) => new(MetalDeclarationKind.Global, name, [declaration]);

	private static (List<MetalDeclaration> Shared, List<List<MetalDeclaration>> Remaining) Split(params IReadOnlyList<MetalDeclaration>[] branches)
	{
		List<List<MetalDeclaration>> remaining = branches.Select(_ => new List<MetalDeclaration>()).ToList();
		List<MetalDeclaration> shared = MetalSharedDeclarations.Split(branches, remaining);
		return (shared, remaining);
	}

	[Test]
	public async Task IdenticalDeclarationsAreSharedAndDifferentOnesStayInTheirBranches()
	{
		(List<MetalDeclaration> shared, List<List<MetalDeclaration>> remaining) = Split(
			[Buffer("UnityPerDraw", "float4x4 unity_ObjectToWorld;"), Global("float4 _Color;", "_Color")],
			[Buffer("UnityPerDraw", "float4x4 unity_ObjectToWorld;"), Global("float3 _Color;", "_Color")]);

		using (Assert.Multiple())
		{
			await Assert.That(shared.Select(d => d.Name)).IsEquivalentTo(["UnityPerDraw"]);
			await Assert.That(remaining[0].Select(d => d.Text)).IsEquivalentTo(["float4 _Color;"]);
			await Assert.That(remaining[1].Select(d => d.Text)).IsEquivalentTo(["float3 _Color;"]);
		}
	}

	[Test]
	public async Task ConstantBuffersWithTheSameMemberStayInTheirBranches()
	{
		// Single-pass stereo variants read unity_StereoEyeIndex from its own cbuffer, the others from UnityPerFrame.
		(List<MetalDeclaration> shared, List<List<MetalDeclaration>> remaining) = Split(
			[Buffer("UnityPerFrame", "float4x4 unity_MatrixVP;", "int unity_StereoEyeIndex;")],
			[Buffer("UnityStereoEyeIndex", "int unity_StereoEyeIndex;")]);

		using (Assert.Multiple())
		{
			await Assert.That(shared).IsEmpty();
			await Assert.That(remaining[0].Select(d => d.Name)).IsEquivalentTo(["UnityPerFrame"]);
			await Assert.That(remaining[1].Select(d => d.Name)).IsEquivalentTo(["UnityStereoEyeIndex"]);
		}
	}

	[Test]
	public async Task LooseUniformsAndConstantBuffersDeclaringTheSameNameStayInTheirBranches()
	{
		(List<MetalDeclaration> shared, List<List<MetalDeclaration>> remaining) = Split(
			[Global("float4 _MainTex_ST;", "_MainTex_ST")],
			[Buffer("UnityPerMaterial", "float4 _MainTex_ST;")]);

		using (Assert.Multiple())
		{
			await Assert.That(shared).IsEmpty();
			await Assert.That(remaining[0].Select(d => d.Name)).IsEquivalentTo(["_MainTex_ST"]);
			await Assert.That(remaining[1].Select(d => d.Name)).IsEquivalentTo(["UnityPerMaterial"]);
		}
	}
}
