using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.Tests.ProjectRepair.Logic;

/// <summary>
/// The start that a repair gives to a constructor is no difference if it does no harm.
/// </summary>
internal class AnnouncedStartTests
{
	private const string Base = "public class Base { public int a; public string b; protected Base(int x, string y) { a = x; b = y; } }";

	/// <summary>
	/// The machine code has the base constructor in it, so the recovered body stores the fields of the base class.
	/// </summary>
	[Test]
	[Arguments(Base, true, LogicResult.Same)]
	[Arguments(Base, false, LogicResult.Same)]
	[Arguments("public class Base { public int a; public string b; public int more; protected Base(int x, string y) { a = x; b = y; more = 5; } }", true, LogicResult.Different)]
	[Arguments("public class Base { public int a; public string b; public static int count; protected Base(int x, string y) { a = x; b = y; count++; } }", true, LogicResult.Different)]
	public async Task ACallOfAPlainBaseConstructorIsNoDifference(string baseClass, bool isAnnounced, LogicResult expected)
	{
		const string Before = "public class Derived : Base { public int c; public Derived(int v) : base(v, \"n\") { c = v; } }";
		const string After = "public class Derived : Base { public int c; public Derived(int v) : base(default(int), default(string)) { a = v; b = \"n\"; c = v; } }";
		using LogicSample sample = new();
		if (isAnnounced)
		{
			sample.Effects.Add("Derived::.ctor", RepairEffect.CallsBaseConstructor);
		}
		IReadOnlyList<MethodLogic> answers = await sample.Check(baseClass + Before, baseClass + After, ReplaceCall);

		MethodLogic answer = LogicSample.Find(answers, "Derived::.ctor");
		await Assert.That(answer.Result).IsEqualTo(expected).Because(answer.Detail ?? "there is no detail");
	}

	[Test]
	[Arguments(true, LogicResult.Same)]
	[Arguments(false, LogicResult.Different)]
	public async Task AClearedStructureIsOnlyFineIfTheRepairSaysSo(bool isAnnounced, LogicResult expected)
	{
		const string Before = "public struct Spot { public int x; public int y; public Spot(int v) { x = v; y = 0; } }";
		using LogicSample sample = new();
		if (isAnnounced)
		{
			sample.Effects.Add("Spot::.ctor", RepairEffect.ClearsStructure);
		}
		// The recovered body does not store the second field.
		IReadOnlyList<MethodLogic> answers = await sample.Check(Before, "public struct Spot { public int x; public int y; public Spot(int v) : this() { x = v; } }", module =>
		{
			CilInstructionCollection code = module.TopLevelTypes.Single(t => t.Name == "Spot").Methods.Single().CilMethodBody!.Instructions;
			int store = code.ToList().FindLastIndex(i => i.OpCode.Code is CilCode.Stfld);
			code.RemoveRange(store - 2, 3);
		});

		await Assert.That(LogicSample.Find(answers, "Spot::.ctor").Result).IsEqualTo(expected);
	}

	/// <summary>
	/// A base class often makes an empty list. The native compiler puts that into the derived constructor too, so nothing is lost.
	/// </summary>
	[Test]
	[Arguments("bag = new System.Collections.Generic.List<int>();", true, LogicResult.Same)]
	[Arguments("bag = new System.Collections.Generic.List<int>(5);", true, LogicResult.Different)]
	[Arguments("bag = new System.Collections.Generic.List<int>();", false, LogicResult.Different)]
	public async Task ABaseConstructorCanMakeAnEmptyCollection(string creation, bool isStoredAgain, LogicResult expected)
	{
		string library = $"public class Base {{ public int a; public System.Collections.Generic.List<int> bag; protected Base(int x) {{ a = x; {creation} }} }}";
		string again = isStoredAgain ? "bag = new System.Collections.Generic.List<int>();" : "";
		string source = $"public class Derived : Base {{ public Derived(int v) : base(default(int)) {{ a = v; {again} }} }}";
		using LogicSample sample = new();
		sample.Effects.Add("Derived::.ctor", RepairEffect.CallsBaseConstructor);
		IReadOnlyList<MethodLogic> answers = await sample.Check(library + source, library + source, module =>
		{
			// The game has the code of the base constructor and not its call.
			CilInstructionCollection code = module.TopLevelTypes.Single(t => t.Name == "Derived").Methods.Single().CilMethodBody!.Instructions;
			code.RemoveRange(0, code.ToList().FindIndex(i => i.OpCode.Code is CilCode.Call) + 1);
		});

		MethodLogic answer = LogicSample.Find(answers, "Derived::.ctor");
		await Assert.That(answer.Result).IsEqualTo(expected).Because(answer.Detail ?? "there is no detail");
	}

	/// <summary>
	/// Puts the stores of the base constructor in place of its call.
	/// </summary>
	private static void ReplaceCall(ModuleDefinition module)
	{
		TypeDefinition derived = module.TopLevelTypes.Single(t => t.Name == "Derived");
		TypeDefinition @base = module.TopLevelTypes.Single(t => t.Name == "Base");
		CilInstructionCollection code = derived.Methods.Single().CilMethodBody!.Instructions;
		int call = code.ToList().FindIndex(i => i.OpCode.Code is CilCode.Call);
		code.RemoveRange(0, call + 1);
		code.InsertRange(0,
		[
			new CilInstruction(CilOpCodes.Ldarg_0), new CilInstruction(CilOpCodes.Ldarg_1), new CilInstruction(CilOpCodes.Stfld, @base.Fields.Single(f => f.Name == "a")),
			new CilInstruction(CilOpCodes.Ldarg_0), new CilInstruction(CilOpCodes.Ldstr, "n"), new CilInstruction(CilOpCodes.Stfld, @base.Fields.Single(f => f.Name == "b")),
		]);
	}
}
