using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class EngineCallNamesTests
{
	private readonly SampleGame game = new();
	private readonly HashSet<MethodDefinition> engineMethods = [];

	private EngineCallNames Names => new(game.Model, engineMethods.Contains);

	private MethodDefinition AddEngineMethod(TypeDefinition type, string name, params AsmResolver.DotNet.Signatures.TypeSignature[] parameters)
	{
		MethodDefinition method = type.AddMethod(name, MethodAttributes.Static, game.Scripts.CorLibTypeFactory.Void, parameters);
		engineMethods.Add(method);
		return method;
	}

	[Test]
	public async Task ANameWithOrWithoutParametersLeadsToTheMethod()
	{
		TypeDefinition time = game.Scripts.AddType("UnityEngine", "Time");
		MethodDefinition pause = AddEngineMethod(time, "Pause");
		MethodDefinition move = AddEngineMethod(time, "Move", game.Point.Signature.MakeByReferenceType(), game.Int32.Signature);
		time.AddMethod("Managed", MethodAttributes.Static, game.Scripts.CorLibTypeFactory.Void);

		using (Assert.Multiple())
		{
			await Assert.That(Names.Find("UnityEngine.Time::Pause()")?.Definition).IsEqualTo(pause);
			await Assert.That(Names.Find("UnityEngine.Time::Pause")?.Definition).IsEqualTo(pause);
			await Assert.That(Names.Find("UnityEngine.Time::Move(Point&,System.Int32)")?.Definition).IsEqualTo(move);
			await Assert.That(Names.Find("UnityEngine.Time::Move(System.Int32)")).IsNull();
			await Assert.That(Names.Find("UnityEngine.Time::Managed")).IsNull().Because("the engine does not implement it");
			await Assert.That(Names.Find("Time::Pause")).IsNull();
		}
	}

	[Test]
	public async Task ANameThatFitsTwoMethodsLeadsToNone()
	{
		TypeDefinition time = game.Scripts.AddType("UnityEngine", "Time");
		MethodDefinition number = AddEngineMethod(time, "Set", game.Int32.Signature);
		AddEngineMethod(time, "Set", game.Single.Signature);

		using (Assert.Multiple())
		{
			await Assert.That(Names.Find("UnityEngine.Time::Set")).IsNull();
			await Assert.That(Names.Find("UnityEngine.Time::Set(System.Int32)")?.Definition).IsEqualTo(number);
		}
	}

	[Test]
	public async Task NestedTypesHaveASlash()
	{
		TypeDefinition system = game.Scripts.AddType("UnityEngine", "ParticleSystem");
		TypeDefinition module = new(null, "MainModule", TypeAttributes.NestedPublic, game.Scripts.ImportCore("ValueType"));
		system.NestedTypes.Add(module);
		MethodDefinition get = AddEngineMethod(module, "get_duration", module.ToTypeSignature().MakeByReferenceType());

		await Assert.That(Names.Find("UnityEngine.ParticleSystem/MainModule::get_duration(UnityEngine.ParticleSystem/MainModule&)")?.Definition).IsEqualTo(get);
	}
}
