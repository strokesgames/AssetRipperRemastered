using AssetRipper.ShaderDecompiler.Compute;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Tests for the parts of the compute shader writer that handle kernels translated to HLSL text: shared declarations, the t#
/// registers of textures and buffers, and loop exits.
/// </summary>
internal class ComputeTextKernelTests
{
	[Test]
	public async Task DeclarationsEveryKernelWritesTheSameWayAreShared()
	{
		ComputeTextDeclaration count = Global("_Count", "uint _Count;");
		ComputeTextDeclaration input = Resource("_Input", "Texture2D _Input : register(t0);");
		List<IReadOnlyList<ComputeTextDeclaration>> branches =
		[
			[count, input, Global("_Scale", "float _Scale;")],
			[count, input],
		];

		List<ComputeTextDeclaration> shared = ComputeTextDeclarationMerger.Merge(branches, out List<List<ComputeTextDeclaration>> perBranch);

		using (Assert.Multiple())
		{
			await Assert.That(shared.Select(d => d.Name)).IsEquivalentTo(["_Count", "_Scale", "_Input"]);
			await Assert.That(perBranch[0]).IsEmpty();
			await Assert.That(perBranch[1]).IsEmpty();
		}
	}

	[Test]
	public async Task ADeclarationAnotherKernelWritesDifferentlyStaysInTheBranches()
	{
		// The same resource in another register, and a loose uniform that another kernel has in a cbuffer.
		List<IReadOnlyList<ComputeTextDeclaration>> branches =
		[
			[Resource("_Input", "Texture2D _Input : register(t0);"), Global("_Count", "uint _Count;")],
			[Resource("_Input", "Texture2D _Input : register(t1);"), new ComputeTextDeclaration(ComputeTextDeclarationKind.ConstantBuffer, "Params", "cbuffer Params\n{\n\tuint _Count;\n};", ["Params", "_Count"])],
		];

		List<ComputeTextDeclaration> shared = ComputeTextDeclarationMerger.Merge(branches, out List<List<ComputeTextDeclaration>> perBranch);

		using (Assert.Multiple())
		{
			await Assert.That(shared).IsEmpty();
			await Assert.That(perBranch[0].Select(d => d.Text)).IsEquivalentTo(["uint _Count;", "Texture2D _Input : register(t0);"]);
			await Assert.That(perBranch[1].Select(d => d.Name)).IsEquivalentTo(["Params", "_Input"]);
		}
	}

	[Test]
	public async Task ThreadGroupMemoryConstantsAndHelpersAreNeverShared()
	{
		ComputeTextDeclaration memory = new(ComputeTextDeclarationKind.GroupShared, "TGSM0", "groupshared uint TGSM0[64];", ["TGSM0"]);
		ComputeTextDeclaration constant = new(ComputeTextDeclarationKind.Constant, "table", "static const uint table[2] = { 1, 2 };", ["table"]);
		ComputeTextDeclaration helper = new(ComputeTextDeclarationKind.Function, "helper", "uint helper(uint x)\n{\n\treturn x;\n}", ["helper"]);

		List<ComputeTextDeclaration> shared = ComputeTextDeclarationMerger.Merge([[memory, constant, helper], [memory, constant, helper]], out List<List<ComputeTextDeclaration>> perBranch);

		using (Assert.Multiple())
		{
			await Assert.That(shared).IsEmpty();
			await Assert.That(perBranch[0]).Count().IsEqualTo(3);
			await Assert.That(perBranch[1]).Count().IsEqualTo(3);
		}
	}

	[Test]
	public async Task ADeclarationNamingAStructThatStaysInTheBranchesIsNotShared()
	{
		ComputeTextDeclaration buffer = Resource("_Items", "StructuredBuffer<Item> _Items : register(t0);");
		List<IReadOnlyList<ComputeTextDeclaration>> branches =
		[
			[new ComputeTextDeclaration(ComputeTextDeclarationKind.StructType, "Item", "struct Item\n{\n\tuint value[1];\n};", ["Item"]), buffer],
			[new ComputeTextDeclaration(ComputeTextDeclarationKind.StructType, "Item", "struct Item\n{\n\tuint value[2];\n};", ["Item"]), buffer],
		];

		List<ComputeTextDeclaration> shared = ComputeTextDeclarationMerger.Merge(branches, out List<List<ComputeTextDeclaration>> perBranch);

		using (Assert.Multiple())
		{
			await Assert.That(shared).IsEmpty();
			await Assert.That(perBranch[0].Select(d => d.Kind)).IsEquivalentTo([ComputeTextDeclarationKind.StructType, ComputeTextDeclarationKind.Resource]);
		}
	}

	[Test]
	public async Task TexturesAndBuffersGetTheirRegistersInTheOrderOfTheirBindings()
	{
		Dictionary<string, int> registers = ComputeTextRegisters.RankShaderResources([("_Second", 3), ("_First", 1)], [("_Late", 9), ("_Early", 2)]);
		List<ComputeTextDeclaration> declarations = ComputeTextRegisters.Apply(
		[
			Resource("_Early", "StructuredBuffer<uint> _Early;"),
			Resource("_Second", "Texture2D _Second;"),
			Resource("_View", "RWByteAddressBuffer _View : register(u0);"),
			Global("_First", "float _First;"),
		], registers);

		using (Assert.Multiple())
		{
			await Assert.That(registers.OrderBy(p => p.Value).Select(p => p.Key)).IsEquivalentTo(["_First", "_Second", "_Early", "_Late"], CollectionOrdering.Matching);
			await Assert.That(declarations.Select(d => d.Text)).IsEquivalentTo(
			[
				"StructuredBuffer<uint> _Early : register(t2);",
				"Texture2D _Second : register(t1);",
				"RWByteAddressBuffer _View : register(u0);",
				"float _First;",
			]);
		}
	}

	[Test]
	public async Task LoopExitsAreFlattenedIntoConditionalJumps()
	{
		List<string> lines = ComputeTextJumps.Flatten(
		[
			"\twhile (true)",
			"\t{",
			"\t\tif (a >= b)",
			"\t\t{",
			"\t\t\tbreak;",
			"\t\t}",
			"\t\tif (c)",
			"\t\t{",
			"\t\t\tcontinue;",
			"\t\t}",
			"\t\telse",
			"\t\t{",
			"\t\t\tx = 1;",
			"\t\t}",
			"\t\tif (d)",
			"\t\t{",
			"\t\t\tx = 2;",
			"\t\t\tbreak;",
			"\t\t}",
			"\t}",
		]);

		using (Assert.Multiple())
		{
			await Assert.That(lines[2]).IsEqualTo("\t\t[flatten] if (a >= b)");
			await Assert.That(lines[6]).IsEqualTo("\t\tif (c)");
			await Assert.That(lines[14]).IsEqualTo("\t\tif (d)");
			await Assert.That(lines).Count().IsEqualTo(20);
		}
	}

	private static ComputeTextDeclaration Global(string name, string text)
	{
		return new ComputeTextDeclaration(ComputeTextDeclarationKind.Global, name, text, [name]);
	}

	private static ComputeTextDeclaration Resource(string name, string text)
	{
		return new ComputeTextDeclaration(ComputeTextDeclarationKind.Resource, name, text, [name]);
	}
}
