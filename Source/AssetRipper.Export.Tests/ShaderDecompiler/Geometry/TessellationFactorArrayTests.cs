using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Geometry;

/// <summary>
/// Tests for the tessellation factors of patch constant structs, which are written as arrays.
/// </summary>
internal class TessellationFactorArrayTests
{
	[Test]
	public async Task TriangleTessellationFactorsAreOneArray()
	{
		List<UsilInputOutput> elements =
		[
			Factor("SV_TessFactor", 0, 0),
			Factor("SV_TessFactor", 1, 1),
			Factor("SV_TessFactor", 2, 2),
			Factor("SV_InsideTessFactor", 0, 3),
		];

		List<HlslStageMember> members = HlslStageStructs.CreateMembers(elements, _ => string.Empty);
		string text = Write(members);

		using (Assert.Multiple())
		{
			await Assert.That(members.Select(m => m.Name)).IsEquivalentTo(new[] { "tessfactor[0]", "tessfactor[1]", "tessfactor[2]", "insidetessfactor" });
			await Assert.That(text).Contains("\tfloat tessfactor[3] : SV_TessFactor;\n");
			await Assert.That(text).Contains("\tfloat insidetessfactor : SV_InsideTessFactor;\n");
			await Assert.That(text).DoesNotContain("SV_TessFactor1");
			await Assert.That(HlslStageStructs.FindMember(members, elements[1])?.Name).IsEqualTo("tessfactor[1]");
		}
	}

	[Test]
	public async Task QuadInsideTessellationFactorsAreAnArrayToo()
	{
		List<UsilInputOutput> elements =
		[
			Factor("SV_TessFactor", 0, 0),
			Factor("SV_TessFactor", 1, 1),
			Factor("SV_TessFactor", 2, 2),
			Factor("SV_TessFactor", 3, 3),
			Factor("SV_InsideTessFactor", 0, 4),
			Factor("SV_InsideTessFactor", 1, 5),
		];

		string text = Write(HlslStageStructs.CreateMembers(elements, _ => string.Empty));

		using (Assert.Multiple())
		{
			await Assert.That(text).Contains("\tfloat tessfactor[4] : SV_TessFactor;\n");
			await Assert.That(text).Contains("\tfloat insidetessfactor[2] : SV_InsideTessFactor;\n");
		}
	}

	[Test]
	public async Task FactorsWithOtherPatchConstantsBetweenThemAreStillOneArray()
	{
		// DXC packs patch constants of up to three components into the rows of the factors, which take the w component.
		List<UsilInputOutput> elements =
		[
			Factor("SV_TessFactor", 0, 0),
			Constant("POSITION", 3, 0),
			Factor("SV_TessFactor", 1, 1),
			Constant("POSITION", 4, 1),
			Factor("SV_TessFactor", 2, 2),
			Factor("SV_InsideTessFactor", 0, 3),
		];

		List<HlslStageMember> members = HlslStageStructs.CreateMembers(elements, _ => string.Empty);
		string text = Write(members);

		using (Assert.Multiple())
		{
			await Assert.That(members.Select(m => m.Name)).IsEquivalentTo(new[] { "tessfactor[0]", "position3", "tessfactor[1]", "position4", "tessfactor[2]", "insidetessfactor" });
			await Assert.That(text).IsEqualTo("""
				struct patchconstants
				{
					float tessfactor[3] : SV_TessFactor;
					float3 position3 : POSITION3;
					float3 position4 : POSITION4;
					float insidetessfactor : SV_InsideTessFactor;
				};

				""".ReplaceLineEndings("\n"));
		}
	}

	[Test]
	public async Task FactorsThatAreNotOneConsecutiveRunStaySeparateMembers()
	{
		// Without the semantic index 0, the elements are not the array a source would declare.
		List<UsilInputOutput> elements =
		[
			Factor("SV_TessFactor", 1, 0),
			Factor("SV_TessFactor", 2, 1),
		];

		List<HlslStageMember> members = HlslStageStructs.CreateMembers(elements, _ => string.Empty);

		await Assert.That(members.Select(m => m.Name)).IsEquivalentTo(new[] { "tessfactor1", "tessfactor2" });
	}

	[Test]
	public async Task ArrayElementsAreReadAndWrittenByIndex()
	{
		List<UsilInputOutput> elements =
		[
			Factor("SV_TessFactor", 0, 0),
			Factor("SV_TessFactor", 1, 1),
		];
		List<HlslStageMember> members = HlslStageStructs.CreateMembers(elements, _ => string.Empty);
		UShaderProgram program = new();
		program.Outputs.AddRange(elements);

		List<string> lines = HlslStageStructs.CopyOutputs(program, elements, members, "o");

		await Assert.That(lines).IsEquivalentTo(new[] { "o.tessfactor[0] = out0.w;", "o.tessfactor[1] = out1.w;" });
	}

	private static UsilInputOutput Factor(string semantic, int index, int register)
	{
		string type = index == 0 ? semantic : $"{semantic}{index}";
		return new UsilInputOutput("float", semantic.ToLowerInvariant(), type, register, 8, true, UsilValueKind.Float, semantic, index, 0);
	}

	private static UsilInputOutput Constant(string semantic, int index, int register)
	{
		return new UsilInputOutput("float3", semantic.ToLowerInvariant(), $"{semantic}{index}", register, 7, true, UsilValueKind.Float, semantic, index, 0);
	}

	private static string Write(List<HlslStageMember> members)
	{
		StringBuilder builder = new();
		HlslStageStructs.WriteStruct(builder, 0, new HlslStageStruct("patchconstants", members));
		return builder.ToString();
	}
}
