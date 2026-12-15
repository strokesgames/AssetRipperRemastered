using AssetRipper.ShaderDecompiler.Metal;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for choosing the declarations a pass writes once for all its variant branches.
/// </summary>
internal class MetalSharedDeclarationsTests
{
	private static MetalDeclaration Buffer(string name, params string[] members)
	{
		return new MetalDeclaration(MetalDeclarationKind.ConstantBuffer, name, [$"cbuffer {name}", "{", .. members.Select(m => "\t" + m), "};"]);
	}

	private static MetalDeclaration Global(string declaration, string name)
	{
		return new(MetalDeclarationKind.Global, name, [declaration]);
	}

	private static MetalDeclaration Struct(string name, params string[] members)
	{
		return new MetalDeclaration(MetalDeclarationKind.Struct, name, [$"struct {name}", "{", .. members.Select(m => "\t" + m), "};"]);
	}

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

	[Test]
	public async Task DeclarationsNamingAStructThatDiffersBetweenBranchesStayInTheirBranches()
	{
		// LOD_FADE_CROSSFADE adds a member to the instancing element struct; the cbuffer of the struct array reads the same in both.
		MetalDeclaration buffer = Buffer("UnityInstancing_PerDraw0", "unity_Builtins0Array_Type unity_Builtins0Array[2];");
		MetalDeclaration plain = Struct("unity_Builtins0Array_Type", "float4x4 unity_ObjectToWorldArray;");
		MetalDeclaration crossfade = Struct("unity_Builtins0Array_Type", "float4x4 unity_ObjectToWorldArray;", "float unity_LODFadeArray;");
		MetalDeclaration perFrame = Buffer("UnityPerFrame", "float4x4 unity_MatrixVP;");

		(List<MetalDeclaration> shared, List<List<MetalDeclaration>> remaining) = Split([plain, buffer, perFrame], [crossfade, buffer, perFrame]);

		using (Assert.Multiple())
		{
			await Assert.That(shared.Select(d => d.Name)).IsEquivalentTo(["UnityPerFrame"]);
			await Assert.That(remaining[0]).IsEquivalentTo([plain, buffer]);
			await Assert.That(remaining[1]).IsEquivalentTo([crossfade, buffer]);
		}
	}

	[Test]
	public async Task StructsNamingAStructThatDiffersBetweenBranchesStayInTheirBranches()
	{
		MetalDeclaration inner = Struct("Inner", "float a;");
		MetalDeclaration otherInner = Struct("Inner", "float a;", "float b;");
		MetalDeclaration outer = Struct("Outer", "Inner value;");
		MetalDeclaration buffer = Buffer("Data", "Outer data;");

		(List<MetalDeclaration> shared, List<List<MetalDeclaration>> remaining) = Split([inner, outer, buffer], [otherInner, outer, buffer]);

		using (Assert.Multiple())
		{
			await Assert.That(shared).IsEmpty();
			await Assert.That(remaining[0]).IsEquivalentTo([inner, outer, buffer]);
			await Assert.That(remaining[1]).IsEquivalentTo([otherInner, outer, buffer]);
		}
	}

	[Test]
	public async Task SharedConstantBufferWithAMemberOfABranchConstantBufferStaysInItsBranches()
	{
		// UnityPerFrame differs between the branches, so it is not shared. UnityStereoEyeIndex is the same wherever it appears,
		// but shared it would declare unity_StereoEyeIndex a second time in the branch whose UnityPerFrame has it.
		MetalDeclaration perFrame = Buffer("UnityPerFrame", "float4x4 unity_MatrixVP;", "int unity_StereoEyeIndex;");
		MetalDeclaration stereoPerFrame = Buffer("UnityPerFrame", "float4x4 unity_MatrixVP;");
		MetalDeclaration eyeIndex = Buffer("UnityStereoEyeIndex", "int unity_StereoEyeIndex;");

		(List<MetalDeclaration> shared, List<List<MetalDeclaration>> remaining) = Split([perFrame], [stereoPerFrame, eyeIndex]);

		using (Assert.Multiple())
		{
			await Assert.That(shared).IsEmpty();
			await Assert.That(remaining[0]).IsEquivalentTo([perFrame]);
			await Assert.That(remaining[1]).IsEquivalentTo([stereoPerFrame, eyeIndex]);
		}
	}
}
