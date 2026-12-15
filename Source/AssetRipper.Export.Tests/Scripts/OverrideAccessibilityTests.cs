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

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// Tests that decompiled overrides are declared with the accessibility the C# compiler requires (CS0507).
/// </summary>
/// <remarks>
/// The corpus imitates Netcode for GameObjects: its IL post-processor gives game classes overrides of
/// <c>protected internal</c> members of the package's assembly, and those overrides keep the base member's attributes.
/// It also imitates Mirror, whose weaver gives game classes <c>public</c> overrides of <c>protected</c> members.
/// </remarks>
internal class OverrideAccessibilityTests
{
	private const string GameAssembly = "Assembly-CSharp";
	private const string NetcodeAssembly = "Unity.Netcode.Runtime";
	private const string MirrorAssembly = "Mirror";
	private const string CoreAssembly = "Game.Core";
	private static readonly UnityVersion Unity2021 = UnityVersion.Parse("2021.3.58f1");

	[Test]
	public async Task ProtectedInternalOverridesOfAnotherAssemblyBecomeProtected()
	{
		string player = ReadScript(Export(ScriptExportMode.Hybrid, null), "Player.cs");

		using (Assert.Multiple())
		{
			await Assert.That(player).Contains("protected override string __getTypeName()");
			await Assert.That(player).Matches(@"protected override int Owner\s*\{\s*get").Because("both accessors were protected internal");
			await Assert.That(player).Matches(@"protected override int this\[int index\]");
			await Assert.That(player).Contains("protected override event Action Spawned");
			await Assert.That(player).DoesNotContain("protected internal").Because("Netcode does not grant the game internal access");
		}
	}

	[Test]
	public async Task AnAccessorKeepsItsOwnAccessibility()
	{
		string player = ReadScript(Export(ScriptExportMode.Hybrid, null), "Player.cs");

		using (Assert.Multiple())
		{
			await Assert.That(player).Matches(@"public override int Tick\s*\{\s*get\s*\{[^}]*\}\s*protected set");
			// The override only has a setter, so the property is declared as public as the base property, and the setter as protected.
			await Assert.That(player).Matches(@"public override int Health\s*\{\s*protected set");
		}
	}

	[Test]
	public async Task OverridesThatAlreadyCompileAreUnchanged()
	{
		VirtualFileSystem fileSystem = Export(ScriptExportMode.Hybrid, null);
		string player = ReadScript(fileSystem, "Player.cs");
		string relay = ReadScript(fileSystem, "Relay.cs");

		using (Assert.Multiple())
		{
			await Assert.That(player).Contains("protected override void __initializeVariables()");
			await Assert.That(player).Contains("public override void OnNetworkSpawn()");
			await Assert.That(relay).Contains("protected internal virtual void Ping()").Because("a member that overrides nothing keeps its accessibility");
		}
	}

	[Test]
	public async Task AnOverrideOfARewrittenOverrideFollowsIt()
	{
		// Captain derives from Player in the same assembly, so it overrides Player's member, which is now protected.
		string captain = ReadScript(Export(ScriptExportMode.Hybrid, null), "Captain.cs");

		using (Assert.Multiple())
		{
			await Assert.That(captain).Contains("protected override string __getTypeName()");
			await Assert.That(captain).DoesNotContain("protected internal");
		}
	}

	[Test]
	public async Task AProtectedOverrideOfAProtectedInternalMemberInTheSameAssemblyBecomesProtectedInternal()
	{
		string relay = ReadScript(Export(ScriptExportMode.Hybrid, null), "RelayChild.cs");

		await Assert.That(relay).Contains("protected internal override void Ping()");
	}

	[Test]
	[Arguments(GameAssembly, true)]
	[Arguments("assembly-csharp", true)]
	[Arguments(GameAssembly + ", PublicKeyToken=b77a5c561934e089", true)]
	[Arguments(GameAssembly + ", PublicKey=00000000000000000400000000000000", false)]
	[Arguments("Unity.Netcode.Editor", false)]
	public async Task InternalsVisibleToDecidesWhetherProtectedInternalStays(string friend, bool grantsAccess)
	{
		string player = ReadScript(Export(ScriptExportMode.Hybrid, friend), "Player.cs");

		using (Assert.Multiple())
		{
			if (grantsAccess)
			{
				await Assert.That(player).Contains("protected internal override string __getTypeName()");
				await Assert.That(player).Matches(@"public override int Tick\s*\{\s*get\s*\{[^}]*\}\s*protected internal set");
				await Assert.That(player).Contains("protected internal override event Action Spawned");
			}
			else
			{
				// An exported project is not strong-named, so a friend with a public key does not include it.
				await Assert.That(player).Contains("protected override string __getTypeName()");
				await Assert.That(player).DoesNotContain("protected internal");
			}
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task AnExpressionBodiedOverrideGetsTheRequiredAccessibility(bool grantsAccess)
	{
		// Scout's getters are protected, as if the game was compiled against a Netcode build without InternalsVisibleTo.
		// The decompiler writes a getter-only override without an accessor modifier as an expression body.
		string scout = ReadScript(Export(ScriptExportMode.Hybrid, grantsAccess ? GameAssembly : null), "Scout.cs");
		string accessibility = grantsAccess ? "protected internal" : "protected";

		using (Assert.Multiple())
		{
			await Assert.That(scout).Contains($"\t{accessibility} override int Level => 0;");
			await Assert.That(scout).Contains($"\t{accessibility} override int this[int index] => 0;").Because("Player's indexer, which Scout overrides, follows the same rule");
		}
	}

	[Test]
	public async Task PublicOverridesOfProtectedMembersBecomeProtected()
	{
		// Mirror's weaver declares the overrides it adds public, also where the base member is protected.
		VirtualFileSystem fileSystem = Export(ScriptExportMode.Hybrid, null);
		string door = ReadScript(fileSystem, "Door.cs");
		string slidingDoor = ReadScript(fileSystem, "SlidingDoor.cs");

		using (Assert.Multiple())
		{
			await Assert.That(door).Contains("protected override void SerializeSyncVars()");
			await Assert.That(door).Matches(@"protected override int SyncInterval\s*\{\s*get\s*\{[^}]*\}\s*set");
			await Assert.That(slidingDoor).Contains("protected override void SerializeSyncVars()").Because("Door's method, which SlidingDoor overrides, is now protected");
			await Assert.That(slidingDoor).Matches(@"protected override int SyncInterval\s*\{\s*get");
			await Assert.That(slidingDoor).DoesNotContain("public override");
			await Assert.That(slidingDoor).DoesNotContain("public get");
		}
	}

	[Test]
	public async Task AnExpressionBodyBecomesAGetterWhenTheGetterNeedsItsOwnModifier()
	{
		// Mirror's Priority has a protected getter and a public setter, and Door overrides the getter as public.
		string door = ReadScript(Export(ScriptExportMode.Hybrid, null), "Door.cs");

		using (Assert.Multiple())
		{
			await Assert.That(door).Matches(@"public override int Priority\s*\{\s*protected get\s*\{\s*return 0;\s*\}\s*\}");
			await Assert.That(door).DoesNotContain("Priority =>");
		}
	}

	[Test]
	public async Task AnOverrideInAnotherDecompiledAssemblyCountsAsRewritten()
	{
		// Game.Core grants the game internal access, and its Hero base class overrides a protected internal member of Netcode.
		VirtualFileSystem decompiled = Export(ScriptExportMode.Decompiled, null);
		VirtualFileSystem hybrid = Export(ScriptExportMode.Hybrid, null);

		using (Assert.Multiple())
		{
			await Assert.That(ReadScript(decompiled, "HeroBase.cs")).Contains("protected override string __getTypeName()");
			await Assert.That(ReadScript(decompiled, "Hero.cs")).Contains("protected override string __getTypeName()").Because("Game.Core is exported as source, where the base member is protected");
			await Assert.That(ReadScript(hybrid, "Hero.cs")).Contains("protected internal override string __getTypeName()").Because("Game.Core is exported as a DLL, where the base member is protected internal");
		}
	}

	/// <summary>
	/// Exports a game made of a Netcode-like package, a Mirror-like package, an extra game assembly and Assembly-CSharp.
	/// </summary>
	/// <param name="mode">The script export mode.</param>
	/// <param name="friend">The value of the Netcode-like package's InternalsVisibleTo attribute, or null for none.</param>
	private static VirtualFileSystem Export(ScriptExportMode mode, string? friend)
	{
		MonoManager manager = new((_) => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		ModuleDefinition unityEngine = manager.Load(typeof(UnityEngine.Object).Assembly.Location, LocalFileSystem.Instance).ManifestModule!;
		TypeDefinition monoBehaviour = unityEngine.TopLevelTypes.Single(t => t.Name == "MonoBehaviour");
		const MethodAttributes Accessor = MethodAttributes.SpecialName;
		const MethodAttributes BaseVirtual = MethodAttributes.Virtual | MethodAttributes.NewSlot;

		ModuleDefinition netcode = CreateModule(NetcodeAssembly, unityEngine);
		if (friend is not null)
		{
			AddInternalsVisibleTo(netcode, friend);
		}
		TypeDefinition networkBehaviour = AddType(netcode, monoBehaviour, "Unity.Netcode", "NetworkBehaviour");
		AddDefaultMember(networkBehaviour);
		AddMembers(networkBehaviour, BaseVirtual);
		// protected internal virtual int Level { get; }
		AddProperty(networkBehaviour, "Level", AddMethod(networkBehaviour, "get_Level", MethodSignature.CreateInstance(netcode.CorLibTypeFactory.Int32), MethodAttributes.FamilyOrAssembly | Accessor | BaseVirtual, ReturnZero()), null);
		Read(manager, netcode);

		ModuleDefinition mirror = CreateModule(MirrorAssembly, unityEngine);
		TypeDefinition mirrorBehaviour = AddType(mirror, monoBehaviour, "Mirror", "NetworkBehaviour");
		AddMethod(mirrorBehaviour, "SerializeSyncVars", MethodSignature.CreateInstance(mirror.CorLibTypeFactory.Void), MethodAttributes.Family | BaseVirtual, new CilInstruction(CilOpCodes.Ret));
		// protected virtual int SyncInterval { get; set; }
		AddProperty(mirrorBehaviour, "SyncInterval",
			AddMethod(mirrorBehaviour, "get_SyncInterval", MethodSignature.CreateInstance(mirror.CorLibTypeFactory.Int32), MethodAttributes.Family | Accessor | BaseVirtual, ReturnZero()),
			AddMethod(mirrorBehaviour, "set_SyncInterval", MethodSignature.CreateInstance(mirror.CorLibTypeFactory.Void, [mirror.CorLibTypeFactory.Int32]), MethodAttributes.Family | Accessor | BaseVirtual, new CilInstruction(CilOpCodes.Ret)));
		// public virtual int Priority { protected get; set; }
		AddProperty(mirrorBehaviour, "Priority",
			AddMethod(mirrorBehaviour, "get_Priority", MethodSignature.CreateInstance(mirror.CorLibTypeFactory.Int32), MethodAttributes.Family | Accessor | BaseVirtual, ReturnZero()),
			AddMethod(mirrorBehaviour, "set_Priority", MethodSignature.CreateInstance(mirror.CorLibTypeFactory.Void, [mirror.CorLibTypeFactory.Int32]), MethodAttributes.Public | Accessor | BaseVirtual, new CilInstruction(CilOpCodes.Ret)));
		Read(manager, mirror);

		ModuleDefinition core = CreateModule(CoreAssembly, unityEngine);
		AddInternalsVisibleTo(core, GameAssembly);
		TypeDefinition heroBase = AddType(core, networkBehaviour, "Game", "HeroBase");
		AddMethod(heroBase, "__getTypeName", MethodSignature.CreateInstance(core.CorLibTypeFactory.String), MethodAttributes.FamilyOrAssembly | MethodAttributes.Virtual, ReturnNull());
		Read(manager, core);

		ModuleDefinition game = CreateModule(GameAssembly, unityEngine);
		TypeDefinition player = AddType(game, networkBehaviour, null, "Player");
		AddDefaultMember(player);
		AddMembers(player, MethodAttributes.Virtual);
		TypeDefinition captain = AddType(game, player, null, "Captain");
		AddMethod(captain, "__getTypeName", MethodSignature.CreateInstance(game.CorLibTypeFactory.String), MethodAttributes.FamilyOrAssembly | MethodAttributes.Virtual, ReturnNull());
		TypeDefinition hero = AddType(game, heroBase, null, "Hero");
		AddMethod(hero, "__getTypeName", MethodSignature.CreateInstance(game.CorLibTypeFactory.String), MethodAttributes.FamilyOrAssembly | MethodAttributes.Virtual, ReturnNull());
		TypeDefinition relay = AddType(game, monoBehaviour, null, "Relay");
		AddMethod(relay, "Ping", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void), MethodAttributes.FamilyOrAssembly | MethodAttributes.Virtual | MethodAttributes.NewSlot, new CilInstruction(CilOpCodes.Ret));
		TypeDefinition relayChild = AddType(game, relay, null, "RelayChild");
		AddMethod(relayChild, "Ping", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void), MethodAttributes.Family | MethodAttributes.Virtual, new CilInstruction(CilOpCodes.Ret));
		// Getter-only overrides that are protected, whether or not Netcode grants internal access.
		TypeDefinition scout = AddType(game, player, null, "Scout");
		AddDefaultMember(scout);
		AddProperty(scout, "Level", AddMethod(scout, "get_Level", MethodSignature.CreateInstance(game.CorLibTypeFactory.Int32), MethodAttributes.Family | Accessor | MethodAttributes.Virtual, ReturnZero()), null);
		AddIndexer(scout, MethodAttributes.Family | Accessor | MethodAttributes.Virtual);
		// The overrides Mirror's weaver adds, which are public whatever the base member's accessibility.
		TypeDefinition door = AddType(game, mirrorBehaviour, null, "Door");
		AddMethod(door, "SerializeSyncVars", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void), MethodAttributes.Public | MethodAttributes.Virtual, new CilInstruction(CilOpCodes.Ret));
		AddProperty(door, "SyncInterval",
			AddMethod(door, "get_SyncInterval", MethodSignature.CreateInstance(game.CorLibTypeFactory.Int32), MethodAttributes.Public | Accessor | MethodAttributes.Virtual, ReturnZero()),
			AddMethod(door, "set_SyncInterval", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void, [game.CorLibTypeFactory.Int32]), MethodAttributes.Public | Accessor | MethodAttributes.Virtual, new CilInstruction(CilOpCodes.Ret)));
		AddProperty(door, "Priority", AddMethod(door, "get_Priority", MethodSignature.CreateInstance(game.CorLibTypeFactory.Int32), MethodAttributes.Public | Accessor | MethodAttributes.Virtual, ReturnZero()), null);
		TypeDefinition slidingDoor = AddType(game, door, null, "SlidingDoor");
		AddMethod(slidingDoor, "SerializeSyncVars", MethodSignature.CreateInstance(game.CorLibTypeFactory.Void), MethodAttributes.Public | MethodAttributes.Virtual, new CilInstruction(CilOpCodes.Ret));
		AddProperty(slidingDoor, "SyncInterval", AddMethod(slidingDoor, "get_SyncInterval", MethodSignature.CreateInstance(game.CorLibTypeFactory.Int32), MethodAttributes.Public | Accessor | MethodAttributes.Virtual, ReturnZero()), null);
		Read(manager, game);

		ProcessedAssetCollection collection = AssetCreator.CreateCollection(Unity2021);
		IMonoScript script = collection.CreateMonoScript();
		script.ClassName_R = "Player";
		script.AssemblyName = GameAssembly;

		FullConfiguration settings = new();
		settings.ExportSettings.ScriptExportMode = mode;
		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, manager, null);
		ExportHandler handler = new(settings);
		handler.Process(gameData);
		VirtualFileSystem fileSystem = new();
		handler.Export(gameData, "/output", fileSystem);
		return fileSystem;
	}

	/// <summary>
	/// Adds the members Netcode's base class declares, or the overrides its post-processor adds to a game class.
	/// </summary>
	private static void AddMembers(TypeDefinition type, MethodAttributes virtualness)
	{
		ModuleDefinition module = type.DeclaringModule!;
		CorLibTypeFactory types = module.CorLibTypeFactory;
		const MethodAttributes FamilyOrAssembly = MethodAttributes.FamilyOrAssembly;
		const MethodAttributes Accessor = MethodAttributes.SpecialName;

		AddMethod(type, "__getTypeName", MethodSignature.CreateInstance(types.String), FamilyOrAssembly | virtualness, ReturnNull());
		AddMethod(type, "__initializeVariables", MethodSignature.CreateInstance(types.Void), MethodAttributes.Family | virtualness, new CilInstruction(CilOpCodes.Ret));
		AddMethod(type, "OnNetworkSpawn", MethodSignature.CreateInstance(types.Void), MethodAttributes.Public | virtualness, new CilInstruction(CilOpCodes.Ret));

		// protected internal int Owner { get; set; }
		AddProperty(type, "Owner",
			AddMethod(type, "get_Owner", MethodSignature.CreateInstance(types.Int32), FamilyOrAssembly | Accessor | virtualness, ReturnZero()),
			AddMethod(type, "set_Owner", MethodSignature.CreateInstance(types.Void, [types.Int32]), FamilyOrAssembly | Accessor | virtualness, new CilInstruction(CilOpCodes.Ret)));
		// public int Tick { get; protected internal set; }
		AddProperty(type, "Tick",
			AddMethod(type, "get_Tick", MethodSignature.CreateInstance(types.Int32), MethodAttributes.Public | Accessor | virtualness, ReturnZero()),
			AddMethod(type, "set_Tick", MethodSignature.CreateInstance(types.Void, [types.Int32]), FamilyOrAssembly | Accessor | virtualness, new CilInstruction(CilOpCodes.Ret)));
		// public int Health { get; protected internal set; }, of which a game class only overrides the setter
		bool isBase = (virtualness & MethodAttributes.NewSlot) != 0;
		MethodDefinition? healthGetter = isBase
			? AddMethod(type, "get_Health", MethodSignature.CreateInstance(types.Int32), MethodAttributes.Public | Accessor | virtualness, ReturnZero())
			: null;
		AddProperty(type, "Health", healthGetter,
			AddMethod(type, "set_Health", MethodSignature.CreateInstance(types.Void, [types.Int32]), FamilyOrAssembly | Accessor | virtualness, new CilInstruction(CilOpCodes.Ret)));
		// protected internal int this[int index] { get; }
		AddIndexer(type, FamilyOrAssembly | Accessor | virtualness);
		// protected internal event Action Spawned
		TypeReference action = new(module, types.CorLibScope, "System", "Action");
		TypeSignature actionType = action.ToTypeSignature(false);
		MethodDefinition add = AddMethod(type, "add_Spawned", MethodSignature.CreateInstance(types.Void, [actionType]), FamilyOrAssembly | Accessor | virtualness, new CilInstruction(CilOpCodes.Ret));
		MethodDefinition remove = AddMethod(type, "remove_Spawned", MethodSignature.CreateInstance(types.Void, [actionType]), FamilyOrAssembly | Accessor | virtualness, new CilInstruction(CilOpCodes.Ret));
		add.ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));
		remove.ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));
		EventDefinition spawned = new("Spawned", default, action);
		spawned.SetSemanticMethods(add, remove, null);
		type.Events.Add(spawned);
	}

	private static void AddProperty(TypeDefinition type, string name, MethodDefinition? getter, MethodDefinition? setter)
	{
		setter?.ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));
		PropertyDefinition property = new(name, default, PropertySignature.CreateInstance(type.DeclaringModule!.CorLibTypeFactory.Int32));
		property.SetSemanticMethods(getter, setter);
		type.Properties.Add(property);
	}

	/// <summary>
	/// Adds <c>int this[int index] { get; }</c>, which the type needs <see cref="AddDefaultMember"/> for.
	/// </summary>
	private static void AddIndexer(TypeDefinition type, MethodAttributes attributes)
	{
		CorLibTypeFactory types = type.DeclaringModule!.CorLibTypeFactory;
		MethodDefinition item = AddMethod(type, "get_Item", MethodSignature.CreateInstance(types.Int32, [types.Int32]), attributes, ReturnZero());
		item.ParameterDefinitions.Add(new ParameterDefinition(1, "index", default));
		PropertyDefinition indexer = new("Item", default, PropertySignature.CreateInstance(types.Int32, [types.Int32]));
		indexer.SetSemanticMethods(item, null);
		type.Properties.Add(indexer);
	}

	private static CilInstruction[] ReturnNull()
	{
		return [new CilInstruction(CilOpCodes.Ldnull), new CilInstruction(CilOpCodes.Ret)];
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
