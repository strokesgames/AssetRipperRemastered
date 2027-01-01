using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Tests the empty methods of IL2CPP games that have an <c>out</c> parameter which is a pointer (CS0234, CS0246, CS0269).
/// </summary>
internal class PointerStubTests
{
	private const string Scripts = "Assembly-CSharp";

	private const string Source = """
		namespace Game
		{
			public struct State { public int Value; }

			public unsafe class Simulation
			{
				public bool TryGet(int player, out State* state, out string name) { state = null; name = null; return false; }
				public void Find(out void** first, ref State* second) { first = null; }
				public void Write(out State* state) { state = null; Write(out state); }
			}
		}
		""";

	[Test]
	public async Task PointersGetANumber()
	{
		FaultyGame game = await FaultyGame.Create(MakeStubs, (Scripts, Source));

		ExportedGame before = await game.Export(typeof(PointerStubProcessor));
		ExportedGame after = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(before.ErrorCodes).Contains("CS0234").Or.Contains("CS0246");
			await Assert.That(after.Errors).IsEmpty();
			await Assert.That(after.GetScript("Simulation")).Contains("state = null;").And.Contains("name = null;").And.Contains("first = null;");
		}
	}

	[Test]
	public async Task OnlyTheStoresOfPointersChange()
	{
		FaultyGame game = await FaultyGame.Create(MakeStubs, (Scripts, Source));
		LoadedGame loaded = game.Load();

		new PointerStubProcessor(_ => new HashSet<string>([Scripts])).Process(loaded.Data);

		await Assert.That(GetCode(loaded, "TryGet")).IsEqualTo("ldarg.2 ldc.i4.0 conv.u stind.i ldarg.3 ldnull stind.ref ldc.i4.0 ret");
	}

	[Test]
	public async Task GamesWithTheirOriginalCodeAreLeftAlone()
	{
		FaultyGame game = await FaultyGame.Create(ScriptingBackend.Mono, MakeStubs, (Scripts, Source));
		LoadedGame loaded = game.Load();

		new PointerStubProcessor(_ => new HashSet<string>([Scripts])).Process(loaded.Data);

		await Assert.That(GetCode(loaded, "TryGet")).IsEqualTo("ldarg.2 ldnull stind.ref ldarg.3 ldnull stind.ref ldc.i4.0 ret");
	}

	private static string GetCode(LoadedGame game, string name)
	{
		return string.Join(' ', game.GetType("Game.Simulation").Methods.Single(m => m.Name == name).CilMethodBody!.Instructions.Select(i => i.OpCode.ToString()));
	}

	/// <summary>
	/// Gives the methods the bodies that Cpp2IL makes.
	/// </summary>
	private static void MakeStubs(LoadedGame game)
	{
		foreach (MethodDefinition method in game.GetType("Game.Simulation").Methods.Where(m => m.Name!.Value is "TryGet" or "Find"))
		{
			CilMethodBody body = new();
			foreach (ParameterDefinition parameter in method.ParameterDefinitions.Where(p => p.IsOut))
			{
				body.Instructions.Add(CilOpCodes.Ldarg, method.Parameters[parameter.Sequence - 1]);
				body.Instructions.Add(CilOpCodes.Ldnull);
				body.Instructions.Add(CilOpCodes.Stind_Ref);
			}
			if (method.Name == "TryGet")
			{
				body.Instructions.Add(CilOpCodes.Ldc_I4_0);
			}
			body.Instructions.Add(CilOpCodes.Ret);
			body.Instructions.OptimizeMacros();
			method.CilMethodBody = body;
		}
	}
}
