using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Moving a body into the module of its method.
/// </summary>
internal class GeneratedBodyImporterTests
{
	private readonly EmissionFixture fixture = new();
	private readonly ModuleDefinition plugin;

	private SampleGame Game => fixture.Game;

	public GeneratedBodyImporterTests()
	{
		AssemblyDefinition assembly = new("Plugin", new Version(0, 0, 0, 0));
		plugin = new ModuleDefinition("Plugin.dll", new AssemblyReference(Game.ObjectConstructor.Definition.DeclaringModule!.Assembly!));
		assembly.Modules.Add(plugin);
		Game.Model.Context.AddAssembly(assembly);
	}

	[Test]
	public async Task GeneratingABodyLeavesTheModulesAlone()
	{
		ManagedMethod method = AddPluginMethod();
		int references = plugin.AssemblyReferences.Count;

		GeneratedBody body = fixture.Generate(LiftSpawn(method));

		using (Assert.Multiple())
		{
			await Assert.That(plugin.AssemblyReferences.Count).IsEqualTo(references).Because("the body may still be rejected");
			await Assert.That(method.Definition.CilMethodBody).IsNull();
			await Assert.That(body.Body.Instructions.Select(i => i.Operand).OfType<MethodDefinition>().Count()).IsGreaterThan(0).Because("operands are definitions until then");
		}
	}

	[Test]
	public async Task OperandsBecomeReferencesOfTheModule()
	{
		ManagedMethod method = AddPluginMethod();

		new GeneratedBodyImporter().Attach(method.Definition, fixture.Generate(LiftSpawn(method)));

		CilMethodBody body = method.Definition.CilMethodBody!;
		using (Assert.Multiple())
		{
			foreach (IMetadataMember operand in body.Instructions.Select(i => i.Operand).OfType<IMetadataMember>())
			{
				await Assert.That(operand is MemberReference { DeclaringType: TypeReference }).IsTrue().Because($"{operand} belongs to another module");
			}
			await Assert.That(body.LocalVariables.Count).IsEqualTo(1);
			await Assert.That(body.LocalVariables[0].VariableType.FullName).IsEqualTo("Unit");
			await Assert.That(body.MaxStack).IsEqualTo(2);
		}
	}

	[Test]
	public async Task AnAttachedBodySurvivesWritingAndReading()
	{
		ManagedMethod method = AddPluginMethod();
		new GeneratedBodyImporter().Attach(method.Definition, fixture.Generate(LiftSpawn(method)));

		using MemoryStream stream = new();
		plugin.Write(stream);
		ModuleDefinition read = ModuleDefinition.FromBytes(stream.ToArray());
		CilMethodBody body = read.TopLevelTypes.Single(t => t.Name == "Tool").Methods[0].CilMethodBody!;

		await Assert.That(string.Join("; ", body.Instructions.Select(i => i.OpCode.Mnemonic))).IsEqualTo("newobj; stloc.0; ldloc.0; ldc.i4.5; callvirt; ldloc.0; ret");
	}

	/// <summary>
	/// Arguments and locals with a number above 3 have an operand of their own.
	/// </summary>
	[Test]
	public async Task ManyArgumentsAndLocalsAreFound()
	{
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, [.. Enumerable.Repeat(Game.Int32, 8)]);
		string source = fixture.Print(method, (terms, recorder) =>
		{
			Term sum = terms.Argument(8, Game.Int32);
			for (int i = 1; i < 8; i++)
			{
				Term next = terms.Add(terms.Argument(i, Game.Int32), terms.Constant((UInt128)i, 32));
				sum = terms.Add(terms.Multiply(next, next), sum);
			}
			return sum;
		});

		using (Assert.Multiple())
		{
			await Assert.That(method.Definition.CilMethodBody!.LocalVariables.Count).IsEqualTo(7);
			await Assert.That(method.Definition.CilMethodBody.Instructions.Any(i => i.OpCode.Code is CilCode.Ldarg_S)).IsTrue();
			await Assert.That(method.Definition.CilMethodBody.Instructions.Any(i => i.OpCode.Code is CilCode.Ldloc_S)).IsTrue();
			await Assert.That(source).Contains("P_6 + 7");
			await Assert.That(source).Contains("P_7");
		}
	}

	private ManagedMethod AddPluginMethod()
	{
		TypeDefinition tool = new(null, "Tool", TypeAttributes.Public, plugin.CorLibTypeFactory.Object.Type);
		plugin.TopLevelTypes.Add(tool);
		MethodSignature signature = MethodSignature.CreateStatic(plugin.DefaultImporter.ImportTypeSignature(Game.Unit.Signature));
		MethodDefinition method = new("Make", MethodAttributes.Public | MethodAttributes.Static, signature);
		tool.Methods.Add(method);
		return Game.Model.GetManagedMethod(method);
	}

	/// <summary>
	/// <c>Unit unit = new Unit(); unit.SetHealth(5); return unit;</c>
	/// </summary>
	private LiftedMethod LiftSpawn(ManagedMethod method)
	{
		return EmissionFixture.Lift(method, (terms, recorder) =>
		{
			Term unit = recorder.Allocate(0, Game.Unit);
			recorder.Call(0, Game.FindMethod("Unit", ".ctor"), [unit]);
			recorder.Call(0, Game.FindMethod("Unit", "SetHealth"), [unit, terms.Constant(5, 32)]);
			return unit;
		});
	}
}
