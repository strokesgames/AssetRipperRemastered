using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.SrpBatcher;

/// <summary>
/// Tests for the structural SRP Batcher check of <see cref="SrpBatcherCheck"/>.
/// </summary>
internal class SrpBatcherCheckTests
{
	private static readonly HashSet<string> Properties = new(["_BaseColor", "_Cutoff", "_Color"], StringComparer.Ordinal);

	[Test]
	public async Task ProgramsWithOneMaterialBufferLayoutFollowTheRules()
	{
		string? verdict = SrpBatcherCheck.Evaluate(
		[
			[Buffer("UnityPerMaterial", 32, ("_BaseColor", 0, true), ("_Cutoff", 16, false))],
			[Buffer("UnityPerMaterial", 32, ("_BaseColor", 0, false), ("_Cutoff", 16, true)), Buffer("$Globals", 16, ("_Time", 0, true))],
		], Properties);

		await Assert.That(verdict).IsNull();
	}

	[Test]
	public async Task MaterialBufferOfTwoSizesBreaksTheRules()
	{
		string? verdict = SrpBatcherCheck.Evaluate(
		[
			[Buffer("UnityPerMaterial", 32, ("_BaseColor", 0, true))],
			[Buffer("UnityPerMaterial", 48, ("_BaseColor", 0, true))],
		], Properties);

		await Assert.That(verdict).IsEqualTo("UnityPerMaterial has the sizes 32 and 48.");
	}

	[Test]
	public async Task MaterialPropertyAtTwoOffsetsBreaksTheRules()
	{
		string? verdict = SrpBatcherCheck.Evaluate(
		[
			[Buffer("UnityPerMaterial", 32, ("_Cutoff", 0, true))],
			[Buffer("UnityPerMaterial", 32, ("_Cutoff", 16, true))],
		], Properties);

		await Assert.That(verdict).IsEqualTo("UnityPerMaterial._Cutoff is at the offsets 0 and 16.");
	}

	[Test]
	public async Task MaterialPropertyReadFromTheGlobalsBreaksTheRules()
	{
		// Unity reports this as "Material property is found in another cbuffer than UnityPerMaterial (_Color)".
		string? verdict = SrpBatcherCheck.Evaluate([[Buffer("$Globals", 32, ("_Color", 16, true))]], Properties);

		await Assert.That(verdict).IsEqualTo("The material property _Color is read from $Globals.");
	}

	[Test]
	public async Task UnusedMaterialPropertyInTheGlobalsDoesNotBreakTheRules()
	{
		string? verdict = SrpBatcherCheck.Evaluate([[Buffer("$Globals", 32, ("_Color", 16, false)), Buffer("UnityPerMaterial", 16, ("_Cutoff", 0, true))]], Properties);

		await Assert.That(verdict).IsNull();
	}

	[Test]
	public async Task RelevantPartKeepsTheMaterialBufferAndMaterialPropertiesElsewhere()
	{
		IReadOnlyList<ReflectedConstantBuffer> kept = SrpBatcherCheck.KeepRelevant(
		[
			Buffer("UnityPerMaterial", 32, ("_BaseColor", 0, true), ("_Cutoff", 16, false)),
			Buffer("$Globals", 64, ("_Time", 0, true), ("_Color", 16, true), ("_GlobalsPadding32", 32, false)),
			Buffer("UnityPerDraw", 128, ("unity_ObjectToWorld", 0, true)),
		], Properties);

		using (Assert.Multiple())
		{
			await Assert.That(kept.Select(b => b.Name)).IsEquivalentTo(new[] { "UnityPerMaterial", "$Globals" });
			await Assert.That(kept[0].Members.Select(m => m.Name)).IsEquivalentTo(new[] { "_BaseColor" });
			await Assert.That(kept[1].Members.Select(m => m.Name)).IsEquivalentTo(new[] { "_Color" });
		}
	}

	[Test]
	public async Task DeclarationsAreComparedWithoutIndentationAndRegisters()
	{
		const string first = "\t\t\tcbuffer UnityPerMaterial : register(b1)\n\t\t\t{\n\t\t\t\tfloat4 _BaseColor;\n\t\t\t};\n";
		const string second = "cbuffer UnityPerMaterial\n{\n\tfloat4 _BaseColor;\n};\ncbuffer UnityPerMaterialExtra\n{\n\tfloat x;\n};\n";
		const string third = "cbuffer UnityPerDraw\n{\n\tfloat4x4 unity_ObjectToWorld;\n};\n";

		DeclarationComparison comparison = SrpBatcherCheck.CompareDeclarations([first, second, third, string.Empty], "UnityPerMaterial");

		using (Assert.Multiple())
		{
			await Assert.That(SrpBatcherCheck.FindDeclarations(first, "UnityPerMaterial")).IsEquivalentTo(new[] { "float4 _BaseColor;" });
			await Assert.That(comparison.Passes).IsEqualTo(3).Because("a pass without a program block is not counted");
			await Assert.That(comparison.DeclaringPasses).IsEqualTo(2);
			await Assert.That(comparison.Identical).IsTrue();
			await Assert.That(comparison.IdenticalInEveryPass).IsFalse();
		}
	}

	[Test]
	public async Task DeclarationsWithDifferentMembersAreNotIdentical()
	{
		const string first = "cbuffer UnityPerMaterial\n{\n\tfloat4 _BaseColor;\n\tfloat _Cutoff;\n};\n";
		const string second = "cbuffer UnityPerMaterial\n{\n\tfloat4 _UnityPerMaterialPadding0;\n\tfloat _Cutoff;\n};\n";

		DeclarationComparison comparison = SrpBatcherCheck.CompareDeclarations([first, second], "UnityPerMaterial");

		using (Assert.Multiple())
		{
			await Assert.That(comparison.Identical).IsFalse();
			await Assert.That(comparison.DistinctDeclarations).IsEqualTo(2);
		}
	}

	private static ReflectedConstantBuffer Buffer(string name, int size, params (string Name, int Offset, bool Used)[] members)
	{
		return new ReflectedConstantBuffer(name, size, members.Select(m => new ReflectedConstantBufferMember(m.Name, m.Offset, m.Used)).ToList());
	}
}
