using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using GenericParameter = AsmResolver.DotNet.GenericParameter;

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// Tests that decompiled protected member accesses through a base class reference in static members compile (CS1540).
/// </summary>
/// <remarks>
/// The corpus imitates Netcode for GameObjects: its IL post-processor adds static RPC handlers to game classes that
/// write the protected field <c>NetworkBehaviour.__rpc_exec_stage</c> through a <c>NetworkBehaviour</c> parameter.
/// </remarks>
internal class ProtectedAccessTests
{
	private const string GameAssembly = "Assembly-CSharp";
	private const string NetcodeAssembly = "Unity.Netcode.Runtime";
	private static readonly UnityVersion Unity2021 = UnityVersion.Parse("2021.3.58f1");

	[Test]
	public async Task TheRpcExecStageIsWrittenThroughTheEnclosingClass()
	{
		string player = ReadScript(Export(null), "Player.cs");

		using (Assert.Multiple())
		{
			await Assert.That(player).Contains("((Player)target).__rpc_exec_stage = 1;");
			await Assert.That(player).Contains("((Player)target).__rpc_exec_stage = 0;");
			await Assert.That(player).DoesNotContain("\ttarget.__rpc_exec_stage").Because("every write through the base class reference is rejected by the compiler");
		}
	}

	[Test]
	public async Task MethodsPropertiesIndexersAndEventsAreAccessedThroughTheEnclosingClass()
	{
		string player = ReadScript(Export(null), "Player.cs");

		using (Assert.Multiple())
		{
			await Assert.That(player).Contains("((Player)target).Touch();");
			await Assert.That(player).Contains("((Player)target).Refresh();").Because("Player's override of Refresh does not hide it");
			await Assert.That(player).Contains("((Player)target).Stage = 2;");
			await Assert.That(player).Contains("((Player)target).Stage++;");
			await Assert.That(player).Matches(@"\(\(Player\)target\)\[0\]");
			await Assert.That(player).Matches(@"\(\(Player\)target\)\.Spawned \+=");
		}
	}

	[Test]
	public async Task OnlyTheAccessorThatIsProtectedDecides()
	{
		// Owner has a public getter and a protected setter.
		string player = ReadScript(Export(null), "Player.cs");

		using (Assert.Multiple())
		{
			await Assert.That(player).Contains("((Player)target).Owner = 3;");
			await Assert.That(player).Contains("_ = target.Owner;");
		}
	}

	[Test]
	[Arguments(null, true)]
	[Arguments(GameAssembly, false)]
	public async Task ProtectedInternalMembersAreCastOnlyWithoutInternalAccess(string? friend, bool cast)
	{
		string player = ReadScript(Export(friend), "Player.cs");

		using (Assert.Multiple())
		{
			await Assert.That(player.Contains("((Player)target).Shared = 4;", StringComparison.Ordinal)).IsEqualTo(cast);
			await Assert.That(player.Contains("\ttarget.Shared = 4;", StringComparison.Ordinal)).IsEqualTo(!cast);
		}
	}

	[Test]
	public async Task AccessesThatAlreadyCompileAreUnchanged()
	{
		string player = ReadScript(Export(null), "Player.cs");

		using (Assert.Multiple())
		{
			await Assert.That(player).Contains("\ttarget.Visible = 5;").Because("a public member is accessible through any reference");
			await Assert.That(player).Contains("\tplayer.__rpc_exec_stage = 1;").Because("the receiver is already a Player");
			await Assert.That(player).DoesNotContain("(Player)player");
		}
	}

	[Test]
	public async Task AccessesInInstanceMembersAreUnchanged()
	{
		string player = ReadScript(Export(null), "Player.cs");

		await Assert.That(player).Contains("\tother.__rpc_exec_stage = 1;");
	}

	[Test]
	public async Task AReceiverOfASiblingClassIsUnchanged()
	{
		// A Turret is never a Player. The decompiler casts it to NetworkBehaviour, and a cast of that to Player would always fail.
		string player = ReadScript(Export(null), "Player.cs");

		using (Assert.Multiple())
		{
			await Assert.That(player).Contains("((NetworkBehaviour)turret).__rpc_exec_stage = 1;");
			await Assert.That(player).DoesNotContain("(Player)(NetworkBehaviour)turret");
		}
	}

	[Test]
	public async Task ACastOfTheReceiverIsKeptInsideTheCastToTheEnclosingClass()
	{
		// The IL casts a MonoBehaviour to NetworkBehaviour. A MonoBehaviour can be a Player, so the access gets the cast to Player too.
		string player = ReadScript(Export(null), "Player.cs");

		await Assert.That(player).Contains("((Player)(NetworkBehaviour)behaviour).__rpc_exec_stage = 1;");
	}

	[Test]
	public async Task AGenericClassIsCastToWithItsOwnTypeParameters()
	{
		string spawner = ReadScript(Export(null), "Spawner.cs");

		await Assert.That(spawner).Contains("((Spawner<T>)target).__rpc_exec_stage = 1;");
	}

	[Test]
	public async Task AConversionOperatorOnTheReceiverIsKept()
	{
		// The IL calls NetworkBehaviour's explicit operator on a MonoBehaviour, which the decompiler writes as a cast.
		// Replacing that cast with a cast to Relay would skip the operator's code.
		string relay = ReadScript(Export(null), "Relay.cs");

		await Assert.That(relay).Contains("((Relay)(NetworkBehaviour)behaviour).__rpc_exec_stage = 1;");
	}

	[Test]
	public async Task CodeInANestedClassCastsToTheOuterClass()
	{
		string turret = ReadScript(Export(null), "Turret.cs");

		await Assert.That(turret).Contains("((Turret)target).__rpc_exec_stage = 1;");
	}

	[Test]
	public async Task AnAccessIsUnchangedWhenTheEnclosingClassHidesTheMember()
	{
		// Shadow declares its own __rpc_exec_stage, so a cast to Shadow would write that field instead.
		string shadow = ReadScript(Export(null), "Shadow.cs");

		using (Assert.Multiple())
		{
			await Assert.That(shadow).Contains("\ttarget.__rpc_exec_stage = 1;");
			await Assert.That(shadow).DoesNotContain("(Shadow)target");
		}
	}

	[Test]
	public async Task AnAmbiguousClassNameIsWrittenInFull()
	{
		// GuardBase declares a nested class named Guard, which the short name would mean inside Guard.
		string guard = ReadScript(Export(null), "Guard.cs");

		await Assert.That(guard).Contains("((global::Guard)target).__rpc_exec_stage = 1;");
	}

	[Test]
	public async Task FullyQualifiedTypeNamesAreWrittenInFull()
	{
		string spawner = ReadScript(Export(null, fullyQualified: true), "Spawner.cs");

		await Assert.That(spawner).Contains("((global::Spawner<T>)target).__rpc_exec_stage = 1;");
	}

	[Test]
	public async Task APrivateProtectedMemberOfTheSameAssemblyIsCast()
	{
		string sensor = ReadScript(Export(null), "Sensor.cs");

		await Assert.That(sensor).Contains("((Sensor)probe).level = 1;");
	}

	[Test]
	public async Task AMethodGroupIsConvertedThroughTheEnclosingClass()
	{
		// The decompiler cannot resolve these method groups, so the method is only known from the instruction that creates the delegate.
		string player = ReadScript(Export(null), "Player.cs");

		using (Assert.Multiple())
		{
			await Assert.That(player).Contains("return ((Player)target).Touch;").Because("ldftn names a protected method");
			await Assert.That(player).Contains("return ((Player)target).Refresh;").Because("ldvirtftn names a protected virtual method");
		}
	}

	[Test]
	public async Task ANullConditionalReceiverIsCastInsideTheNullCheck()
	{
		string player = ReadScript(Export(null), "Player.cs");

		await Assert.That(player).Contains("return ((Player)target)?.Stage;");
	}

	[Test]
	public async Task AMethodTypeParameterNamedLikeTheClassMakesTheNameFull()
	{
		// Inside Bind<Player>, the short name Player means the type parameter.
		string player = ReadScript(Export(null), "Player.cs");

		await Assert.That(player).Contains("((global::Player)target).__rpc_exec_stage = 6;");
	}

	[Test]
	public async Task AClassTypeParameterNamedLikeTheOuterClassMakesTheNameFull()
	{
		// Inside Turret.Loader<Turret>, the short name Turret means the type parameter.
		string turret = ReadScript(Export(null), "Turret.cs");

		await Assert.That(turret).Contains("((global::Turret)target).__rpc_exec_stage = 3;");
	}

	[Test]
	public async Task AnAccessIsUnchangedWhenAMethodTypeParameterShadowsTheClassTypeParameter()
	{
		// In __rpc_handler_2<T>, Spawner<T> would mean Spawner of the method's T, which is not the enclosing class.
		string spawner = ReadScript(Export(null), "Spawner.cs");

		using (Assert.Multiple())
		{
			await Assert.That(spawner).Contains("\ttarget.__rpc_exec_stage = 2;");
			await Assert.That(spawner).DoesNotContain("target).__rpc_exec_stage = 2;");
		}
	}

	[Test]
	public async Task ADecompilerCastFromAnotherInstantiationOfTheBaseClassIsUnchanged()
	{
		// Platoon derives from Squad<int>. A Squad<int> can be a Platoon, a Squad<string> never can.
		string platoon = ReadScript(Export(null), "Platoon.cs");

		using (Assert.Multiple())
		{
			await Assert.That(platoon).Contains("((Platoon)(NetworkBehaviour)target).__rpc_exec_stage = 1;");
			await Assert.That(platoon).Contains("\t((NetworkBehaviour)target).__rpc_exec_stage = 2;").Because("a cast of a Squad<string> to Platoon would always fail");
		}
	}

	/// <summary>
	/// Exports a game made of a Netcode-like package and Assembly-CSharp, whose classes access the package's protected members.
	/// </summary>
	/// <param name="friend">The value of the package's InternalsVisibleTo attribute, or null for none.</param>
	/// <param name="fullyQualified">Whether decompiled scripts use fully qualified type names.</param>
	private static VirtualFileSystem Export(string? friend, bool fullyQualified = false)
	{
		MonoManager manager = new((_) => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		ModuleDefinition unityEngine = manager.Load(typeof(UnityEngine.Object).Assembly.Location, LocalFileSystem.Instance).ManifestModule!;
		TypeDefinition monoBehaviour = unityEngine.TopLevelTypes.Single(t => t.Name == "MonoBehaviour");

		ModuleDefinition netcode = CreateModule(NetcodeAssembly, unityEngine);
		if (friend is not null)
		{
			AddInternalsVisibleTo(netcode, friend);
		}
		NetworkBehaviourMembers members = AddNetworkBehaviour(netcode, monoBehaviour);
		Read(manager, netcode);

		ModuleDefinition game = CreateModule(GameAssembly, unityEngine);
		ReferenceImporter importer = game.DefaultImporter;
		TypeSignature networkBehaviour = importer.ImportType(members.Type).ToTypeSignature(false);
		IFieldDescriptor stage = importer.ImportField(members.Stage);

		TypeDefinition player = AddType(game, members.Type, null, "Player");
		AddMethod(player, "Refresh", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void), MethodAttributes.Family | MethodAttributes.Virtual, new CilInstruction(CilOpCodes.Ret));
		TypeDefinition turret = AddType(game, members.Type, null, "Turret");
		AddHandler(player, "__rpc_handler_1", networkBehaviour, "target",
			// target.__rpc_exec_stage = 1; target.Touch(); target.Refresh(); target.__rpc_exec_stage = 0;
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, importer.ImportMethod(members.Touch)),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, importer.ImportMethod(members.Refresh)),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));
		AddHandler(player, "__rpc_handler_2", networkBehaviour, "target",
			// target.Stage = 2; target.Owner = 3; _ = target.Owner; _ = target[0]; target.Spawned += null;
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_2), new(CilOpCodes.Callvirt, importer.ImportMethod(members.SetStage)),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Callvirt, importer.ImportMethod(members.SetOwner)),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, importer.ImportMethod(members.GetOwner)), new(CilOpCodes.Pop),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Callvirt, importer.ImportMethod(members.GetItem)), new(CilOpCodes.Pop),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldnull), new(CilOpCodes.Callvirt, importer.ImportMethod(members.AddSpawned)),
			new(CilOpCodes.Ret));
		AddHandler(player, "__rpc_handler_3", networkBehaviour, "target",
			// target.Stage++;
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Dup), new(CilOpCodes.Callvirt, importer.ImportMethod(members.GetStage)), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add),
			new(CilOpCodes.Callvirt, importer.ImportMethod(members.SetStage)),
			new(CilOpCodes.Ret));
		AddHandler(player, "__rpc_handler_4", networkBehaviour, "target",
			// target.Shared = 4; target.Visible = 5;
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_4), new(CilOpCodes.Stfld, importer.ImportField(members.Shared)),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stfld, importer.ImportField(members.Visible)),
			new(CilOpCodes.Ret));
		AddHandler(player, "Own", player.ToTypeSignature(false), "player",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));
		AddHandler(player, "Aim", turret.ToTypeSignature(false), "turret",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));
		AddHandler(player, "Wake", importer.ImportType(monoBehaviour).ToTypeSignature(false), "behaviour",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Castclass, importer.ImportType(members.Type)), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));
		MethodDefinition sync = AddMethod(player, "Sync", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void, [networkBehaviour]), MethodAttributes.Public,
			new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));
		sync.ParameterDefinitions.Add(new ParameterDefinition(1, "other", default));
		TypeReference action = new(game, game.CorLibTypeFactory.CorLibScope, "System", "Action");
		MemberReference actionConstructor = action.CreateMemberReference(".ctor", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void, [game.CorLibTypeFactory.Object, game.CorLibTypeFactory.IntPtr]));
		AddFunction(player, "__rpc_handler_5", action.ToTypeSignature(false), networkBehaviour, "target",
			// return target.Touch;
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldftn, importer.ImportMethod(members.Touch)), new(CilOpCodes.Newobj, actionConstructor),
			new(CilOpCodes.Ret));
		AddFunction(player, "__rpc_handler_6", action.ToTypeSignature(false), networkBehaviour, "target",
			// return target.Refresh;
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Dup), new(CilOpCodes.Ldvirtftn, importer.ImportMethod(members.Refresh)), new(CilOpCodes.Newobj, actionConstructor),
			new(CilOpCodes.Ret));
		AddNullConditionalHandler(player, "__rpc_handler_7", networkBehaviour, importer.ImportMethod(members.GetStage));
		AddGenericHandler(player, "Bind", "Player", networkBehaviour,
			// static void Bind<Player>(NetworkBehaviour target) { target.__rpc_exec_stage = 6; }
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_6), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));

		// public class Spawner<T> : NetworkBehaviour
		TypeDefinition spawner = AddType(game, members.Type, null, "Spawner`1");
		spawner.GenericParameters.Add(new GenericParameter("T"));
		AddHandler(spawner, "__rpc_handler_1", networkBehaviour, "target",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));
		AddGenericHandler(spawner, "__rpc_handler_2", "T", networkBehaviour,
			// static void __rpc_handler_2<T>(NetworkBehaviour target) { target.__rpc_exec_stage = 2; }
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_2), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));

		// public class Squad<T> : NetworkBehaviour and public class Platoon : Squad<int>
		TypeDefinition squad = AddType(game, members.Type, null, "Squad`1");
		squad.GenericParameters.Add(new GenericParameter("T"));
		GenericInstanceTypeSignature squadOfInt = new(squad, false, [game.CorLibTypeFactory.Int32]);
		GenericInstanceTypeSignature squadOfString = new(squad, false, [game.CorLibTypeFactory.String]);
		TypeDefinition platoon = new(null, "Platoon", TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.BeforeFieldInit, squadOfInt.ToTypeDefOrRef());
		game.TopLevelTypes.Add(platoon);
		AddMethod(platoon, ".ctor", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void), MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName,
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, new MemberReference(squadOfInt.ToTypeDefOrRef(), ".ctor", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void))), new(CilOpCodes.Ret));
		AddHandler(platoon, "__rpc_handler_1", squadOfInt, "target",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));
		AddHandler(platoon, "__rpc_handler_2", squadOfString, "target",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_2), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));

		// public static class Turret.Handlers
		TypeDefinition handlers = new(null, "Handlers", TypeAttributes.NestedPublic | TypeAttributes.Class | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, game.CorLibTypeFactory.Object.Type);
		turret.NestedTypes.Add(handlers);
		AddHandler(handlers, "Fire", networkBehaviour, "target",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));

		// public static class Turret.Loader<Turret>, whose type parameter has the name of the outer class
		TypeDefinition loader = new(null, "Loader`1", TypeAttributes.NestedPublic | TypeAttributes.Class | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, game.CorLibTypeFactory.Object.Type);
		loader.GenericParameters.Add(new GenericParameter("Turret"));
		turret.NestedTypes.Add(loader);
		AddHandler(loader, "Fire", networkBehaviour, "target",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));

		// public class Shadow : NetworkBehaviour { public new int __rpc_exec_stage; }
		TypeDefinition shadow = AddType(game, members.Type, null, "Shadow");
		shadow.Fields.Add(new FieldDefinition("__rpc_exec_stage", FieldAttributes.Public, game.CorLibTypeFactory.Int32));
		AddHandler(shadow, "__rpc_handler_1", networkBehaviour, "target",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));

		// public class GuardBase : NetworkBehaviour { public class Guard { } } and public class Guard : GuardBase
		TypeDefinition guardBase = AddType(game, members.Type, null, "GuardBase");
		TypeDefinition nestedGuard = new(null, "Guard", TypeAttributes.NestedPublic | TypeAttributes.Class | TypeAttributes.BeforeFieldInit, game.CorLibTypeFactory.Object.Type);
		guardBase.NestedTypes.Add(nestedGuard);
		TypeDefinition guard = AddType(game, guardBase, null, "Guard");
		AddHandler(guard, "__rpc_handler_1", networkBehaviour, "target",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));

		// public class Probe : MonoBehaviour { private protected int level; } and public class Sensor : Probe
		TypeDefinition probe = AddType(game, monoBehaviour, null, "Probe");
		FieldDefinition level = new("level", FieldAttributes.FamilyAndAssembly, game.CorLibTypeFactory.Int32);
		probe.Fields.Add(level);
		TypeDefinition sensor = AddType(game, probe, null, "Sensor");
		AddHandler(sensor, "Calibrate", probe.ToTypeSignature(false), "probe",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, level),
			new(CilOpCodes.Ret));

		// public class Relay : NetworkBehaviour, whose handler converts its argument with NetworkBehaviour's explicit operator
		TypeDefinition relay = AddType(game, members.Type, null, "Relay");
		AddHandler(relay, "Convert", importer.ImportType(monoBehaviour).ToTypeSignature(false), "behaviour",
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, importer.ImportMethod(members.Convert)), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, stage),
			new(CilOpCodes.Ret));
		Read(manager, game);

		ProcessedAssetCollection collection = AssetCreator.CreateCollection(Unity2021);
		IMonoScript script = collection.CreateMonoScript();
		script.ClassName_R = "Player";
		script.AssemblyName = GameAssembly;

		FullConfiguration settings = new();
		settings.ExportSettings.ScriptExportMode = ScriptExportMode.Hybrid;
		settings.ExportSettings.ScriptTypesFullyQualified = fullyQualified;
		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, manager, null);
		ExportHandler handler = new(settings);
		handler.Process(gameData);
		VirtualFileSystem fileSystem = new();
		handler.Export(gameData, "/output", fileSystem);
		return fileSystem;
	}

	/// <summary>
	/// The members of the Netcode-like base class that the game's code accesses.
	/// </summary>
	private sealed record NetworkBehaviourMembers(
		TypeDefinition Type,
		FieldDefinition Stage,
		FieldDefinition Shared,
		FieldDefinition Visible,
		MethodDefinition Touch,
		MethodDefinition Refresh,
		MethodDefinition GetStage,
		MethodDefinition SetStage,
		MethodDefinition GetOwner,
		MethodDefinition SetOwner,
		MethodDefinition GetItem,
		MethodDefinition AddSpawned,
		MethodDefinition Convert);

	/// <summary>
	/// Adds <c>Unity.Netcode.NetworkBehaviour</c> with protected members of every kind.
	/// </summary>
	private static NetworkBehaviourMembers AddNetworkBehaviour(ModuleDefinition module, TypeDefinition monoBehaviour)
	{
		CorLibTypeFactory types = module.CorLibTypeFactory;
		const MethodAttributes Accessor = MethodAttributes.SpecialName;
		TypeDefinition type = AddType(module, monoBehaviour, "Unity.Netcode", "NetworkBehaviour");
		AddDefaultMember(type);

		// protected int __rpc_exec_stage; protected internal int Shared; public int Visible;
		FieldDefinition stage = new("__rpc_exec_stage", FieldAttributes.Family, types.Int32);
		FieldDefinition shared = new("Shared", FieldAttributes.FamilyOrAssembly, types.Int32);
		FieldDefinition visible = new("Visible", FieldAttributes.Public, types.Int32);
		type.Fields.Add(stage);
		type.Fields.Add(shared);
		type.Fields.Add(visible);

		// protected void Touch(); protected virtual void Refresh();
		MethodDefinition touch = AddMethod(type, "Touch", MethodSignature.CreateInstance(types.Void), MethodAttributes.Family, new CilInstruction(CilOpCodes.Ret));
		MethodDefinition refresh = AddMethod(type, "Refresh", MethodSignature.CreateInstance(types.Void), MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.NewSlot, new CilInstruction(CilOpCodes.Ret));

		// protected int Stage { get; set; }
		MethodDefinition getStage = AddMethod(type, "get_Stage", MethodSignature.CreateInstance(types.Int32), MethodAttributes.Family | Accessor, ReturnZero());
		MethodDefinition setStage = AddMethod(type, "set_Stage", MethodSignature.CreateInstance(types.Void, [types.Int32]), MethodAttributes.Family | Accessor, new CilInstruction(CilOpCodes.Ret));
		AddProperty(type, "Stage", getStage, setStage);

		// public int Owner { get; protected set; }
		MethodDefinition getOwner = AddMethod(type, "get_Owner", MethodSignature.CreateInstance(types.Int32), MethodAttributes.Public | Accessor, ReturnZero());
		MethodDefinition setOwner = AddMethod(type, "set_Owner", MethodSignature.CreateInstance(types.Void, [types.Int32]), MethodAttributes.Family | Accessor, new CilInstruction(CilOpCodes.Ret));
		AddProperty(type, "Owner", getOwner, setOwner);

		// protected int this[int index] { get; }
		MethodDefinition getItem = AddMethod(type, "get_Item", MethodSignature.CreateInstance(types.Int32, [types.Int32]), MethodAttributes.Family | Accessor, ReturnZero());
		getItem.ParameterDefinitions.Add(new ParameterDefinition(1, "index", default));
		PropertyDefinition indexer = new("Item", default, PropertySignature.CreateInstance(types.Int32, [types.Int32]));
		indexer.SetSemanticMethods(getItem, null);
		type.Properties.Add(indexer);

		// protected event Action Spawned
		TypeReference action = new(module, types.CorLibScope, "System", "Action");
		TypeSignature actionType = action.ToTypeSignature(false);
		MethodDefinition add = AddMethod(type, "add_Spawned", MethodSignature.CreateInstance(types.Void, [actionType]), MethodAttributes.Family | Accessor, new CilInstruction(CilOpCodes.Ret));
		MethodDefinition remove = AddMethod(type, "remove_Spawned", MethodSignature.CreateInstance(types.Void, [actionType]), MethodAttributes.Family | Accessor, new CilInstruction(CilOpCodes.Ret));
		add.ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));
		remove.ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));
		EventDefinition spawned = new("Spawned", default, action);
		spawned.SetSemanticMethods(add, remove, null);
		type.Events.Add(spawned);

		// public static explicit operator NetworkBehaviour(MonoBehaviour value), which IL allows although C# does not
		TypeSignature monoBehaviourType = module.DefaultImporter.ImportType(monoBehaviour).ToTypeSignature(false);
		MethodDefinition convert = AddMethod(type, "op_Explicit", MethodSignature.CreateStatic(type.ToTypeSignature(false), [monoBehaviourType]), MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName,
			new CilInstruction(CilOpCodes.Ldnull), new CilInstruction(CilOpCodes.Ret));
		convert.ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));

		return new NetworkBehaviourMembers(type, stage, shared, visible, touch, refresh, getStage, setStage, getOwner, setOwner, getItem, add, convert);
	}

	/// <summary>
	/// Adds a static method with one parameter, like the RPC handlers Netcode's post-processor adds.
	/// </summary>
	private static void AddHandler(TypeDefinition type, string name, TypeSignature parameterType, string parameterName, params CilInstruction[] instructions)
	{
		AddFunction(type, name, type.DeclaringModule!.CorLibTypeFactory.Void, parameterType, parameterName, instructions);
	}

	/// <summary>
	/// Adds a static method with one parameter and a return type.
	/// </summary>
	private static void AddFunction(TypeDefinition type, string name, TypeSignature returnType, TypeSignature parameterType, string parameterName, params CilInstruction[] instructions)
	{
		MethodDefinition method = AddMethod(type, name, MethodSignature.CreateStatic(returnType, [parameterType]), MethodAttributes.Private | MethodAttributes.Static, instructions);
		method.ParameterDefinitions.Add(new ParameterDefinition(1, parameterName, default));
	}

	/// <summary>
	/// Adds a static generic method with one type parameter and a parameter named <c>target</c>.
	/// </summary>
	private static void AddGenericHandler(TypeDefinition type, string name, string typeParameter, TypeSignature parameterType, params CilInstruction[] instructions)
	{
		MethodDefinition method = AddMethod(type, name, MethodSignature.CreateStatic(type.DeclaringModule!.CorLibTypeFactory.Void, 1, [parameterType]), MethodAttributes.Private | MethodAttributes.Static, instructions);
		method.GenericParameters.Add(new GenericParameter(typeParameter));
		method.ParameterDefinitions.Add(new ParameterDefinition(1, "target", default));
	}

	/// <summary>
	/// Adds <c>static int? name(NetworkBehaviour target) { return target?.Stage; }</c> in the IL the C# compiler emits for it.
	/// </summary>
	private static void AddNullConditionalHandler(TypeDefinition type, string name, TypeSignature parameterType, IMethodDescriptor getter)
	{
		ModuleDefinition module = type.DeclaringModule!;
		CorLibTypeFactory types = module.CorLibTypeFactory;
		TypeReference nullable = new(module, types.CorLibScope, "System", "Nullable`1");
		GenericInstanceTypeSignature nullableInt = new(nullable, true, [types.Int32]);
		MemberReference constructor = new(nullableInt.ToTypeDefOrRef(), ".ctor", MethodSignature.CreateInstance(types.Void, [new GenericParameterSignature(GenericParameterType.Type, 0)]));
		CilLocalVariable empty = new(nullableInt);
		CilInstruction notNull = new(CilOpCodes.Ldarg_0);
		MethodDefinition method = AddMethod(type, name, MethodSignature.CreateStatic(nullableInt, [parameterType]), MethodAttributes.Private | MethodAttributes.Static,
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brtrue_S, new CilInstructionLabel(notNull)),
			new(CilOpCodes.Ldloca_S, empty), new(CilOpCodes.Initobj, nullableInt.ToTypeDefOrRef()), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			notNull, new(CilOpCodes.Call, getter), new(CilOpCodes.Newobj, constructor), new(CilOpCodes.Ret));
		method.CilMethodBody!.LocalVariables.Add(empty);
		method.ParameterDefinitions.Add(new ParameterDefinition(1, "target", default));
	}

	private static void AddProperty(TypeDefinition type, string name, MethodDefinition getter, MethodDefinition setter)
	{
		setter.ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));
		PropertyDefinition property = new(name, default, PropertySignature.CreateInstance(type.DeclaringModule!.CorLibTypeFactory.Int32));
		property.SetSemanticMethods(getter, setter);
		type.Properties.Add(property);
	}

	private static CilInstruction[] ReturnZero()
	{
		return [new CilInstruction(CilOpCodes.Ldc_I4_0), new CilInstruction(CilOpCodes.Ret)];
	}

	private static void AddInternalsVisibleTo(ModuleDefinition module, string friend)
	{
		CorLibTypeFactory types = module.CorLibTypeFactory;
		TypeReference attribute = new(module, types.CorLibScope, "System.Runtime.CompilerServices", "InternalsVisibleToAttribute");
		MemberReference constructor = attribute.CreateMemberReference(".ctor", MethodSignature.CreateInstance(types.Void, [types.String]));
		module.Assembly!.CustomAttributes.Add(new CustomAttribute(constructor, new CustomAttributeSignature(new CustomAttributeArgument(types.String, friend))));
	}

	/// <summary>
	/// Marks <c>Item</c> as the default member, which makes the decompiler write the property as an indexer.
	/// </summary>
	private static void AddDefaultMember(TypeDefinition type)
	{
		ModuleDefinition module = type.DeclaringModule!;
		CorLibTypeFactory types = module.CorLibTypeFactory;
		TypeReference attribute = new(module, types.CorLibScope, "System.Reflection", "DefaultMemberAttribute");
		MemberReference constructor = attribute.CreateMemberReference(".ctor", MethodSignature.CreateInstance(types.Void, [types.String]));
		type.CustomAttributes.Add(new CustomAttribute(constructor, new CustomAttributeSignature(new CustomAttributeArgument(types.String, "Item"))));
	}

	private static ModuleDefinition CreateModule(string name, ModuleDefinition unityEngine)
	{
		AssemblyDefinition assembly = new(name, new Version(0, 0, 0, 0));
		ModuleDefinition module = new(name + ".dll", unityEngine.AssemblyReferences.First(a => a.Name == "System.Runtime"));
		assembly.Modules.Add(module);
		return module;
	}

	private static TypeDefinition AddType(ModuleDefinition module, TypeDefinition baseType, string? @namespace, string name)
	{
		TypeDefinition type = new(@namespace, name, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.BeforeFieldInit, module.DefaultImporter.ImportType(baseType));
		module.TopLevelTypes.Add(type);
		MethodDefinition baseConstructor = baseType.Methods.First(m => m.IsConstructor && !m.IsStatic);
		AddMethod(type, ".ctor", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void), MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName,
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, module.DefaultImporter.ImportMethod(baseConstructor)), new(CilOpCodes.Ret));
		return type;
	}

	private static MethodDefinition AddMethod(TypeDefinition type, string name, MethodSignature signature, MethodAttributes attributes, params CilInstruction[] instructions)
	{
		MethodDefinition method = new(name, attributes | MethodAttributes.HideBySig, signature);
		method.CilMethodBody = new CilMethodBody();
		method.CilMethodBody.Instructions.AddRange(instructions);
		type.Methods.Add(method);
		return method;
	}

	private static void Read(MonoManager manager, ModuleDefinition module)
	{
		MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		manager.Read(stream, module.Name!);
	}

	private static string ReadScript(VirtualFileSystem fileSystem, string fileName)
	{
		string path = fileSystem.Directory.EnumerateFiles("/output", "*", SearchOption.AllDirectories).Single(f => f.EndsWith("/" + fileName, StringComparison.Ordinal));
		return fileSystem.File.ReadAllText(path);
	}
}
