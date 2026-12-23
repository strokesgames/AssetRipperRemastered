using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets.Bundles;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// The arguments of attributes cannot be read in the metadata of older IL2CPP games, so nothing says that a property is an indexer.
/// </summary>
internal class IndexerRecoveryTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TypeDefinition bag;

	private SampleGame Game => fixture.Game;
	private CorLibTypeFactory Types => Game.Scripts.CorLibTypeFactory;

	public IndexerRecoveryTests()
	{
		ModuleDefinition core = Game.ObjectConstructor.Definition.DeclaringModule!;
		TypeDefinition attribute = new("System.Reflection", "DefaultMemberAttribute", TypeAttributes.Public, Game.Model.ObjectType.Definition);
		core.TopLevelTypes.Add(attribute);
		MethodSignature signature = MethodSignature.CreateInstance(core.CorLibTypeFactory.Void, [core.CorLibTypeFactory.String]);
		attribute.Methods.Add(new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, signature));
		bag = fixture.AddType("Bag", Game.Model.ObjectType.Definition!);
	}

	/// <summary>
	/// <c>static int First(Bag bag) { return bag[0]; }</c>
	/// </summary>
	[Test]
	public async Task AnIndexerIsUsedWithBrackets()
	{
		PropertyDefinition item = AddIndexer("Item", Types.Int32);
		TypeDefinition user = AddUser(item.GetMethod!);

		string before = Print(user);
		Recover(ScriptingBackend.IL2Cpp);

		using (Assert.Multiple())
		{
			await Assert.That(before).Contains("P_0.get_Item(0)").Because("otherwise this test shows nothing");
			await Assert.That(Print(user)).Contains("return P_0[0];");
			await Assert.That(Print(bag)).Contains("public int this[int ");
			await Assert.That(Print(bag)).DoesNotContain("DefaultMember");
		}
	}

	/// <summary>
	/// <c>[IndexerName("Slot")]</c> gives an indexer another name, and so does an obfuscator.
	/// </summary>
	[Test]
	public async Task AnIndexerCanHaveAnyName()
	{
		PropertyDefinition slot = AddIndexer("Slot", Types.Int32);
		AddIndexer("Slot", Types.String);

		Recover(ScriptingBackend.IL2Cpp);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(";", FindNames())).IsEqualTo("Slot");
			await Assert.That(Print(AddUser(slot.GetMethod!))).Contains("return P_0[0];");
		}
	}

	/// <summary>
	/// <c>public string this[int index] { set { } }</c>. Cpp2IL gives the property the type of the index.
	/// </summary>
	[Test]
	public async Task AnIndexerWithoutAGetterHasTheTypeOfItsValue()
	{
		MethodSignature signature = MethodSignature.CreateInstance(Types.Void, [Types.Int32, Types.String]);
		MethodDefinition setter = new("set_Item", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, signature);
		setter.CilMethodBody = CreateBody();
		bag.Methods.Add(setter);
		PropertyDefinition property = new("Item", PropertyAttributes.None, PropertySignature.CreateInstance(Types.Int32, [Types.Int32]));
		property.SetSemanticMethods(null, setter);
		bag.Properties.Add(property);

		Recover(ScriptingBackend.IL2Cpp);

		await Assert.That(Print(bag)).Contains("public string this[int ");
	}

	/// <summary>
	/// An attribute without its argument is replaced, and one that names a member stays.
	/// </summary>
	[Test]
	[Arguments(null, "Item")]
	[Arguments("Other", "Other")]
	public async Task AnAttributeThatNamesAMemberStays(string? given, string expected)
	{
		AddIndexer("Item", Types.Int32);
		AddAttribute(given);

		Recover(ScriptingBackend.IL2Cpp);

		await Assert.That(string.Join(";", FindNames())).IsEqualTo(expected);
	}

	/// <summary>
	/// A Mono game has all its attributes. The attribute never names an indexer that implements an interface explicitly, nothing tells which
	/// of two names is the right one, and a property without parameters is no indexer.
	/// </summary>
	[Test]
	[Arguments(ScriptingBackend.Mono, "Item", "Item")]
	[Arguments(ScriptingBackend.IL2Cpp, "Item", "Slot")]
	[Arguments(ScriptingBackend.IL2Cpp, "IStore.Item", "IStore.Item")]
	[Arguments(ScriptingBackend.IL2Cpp, null, null)]
	public async Task OtherTypesStayAsTheyAre(ScriptingBackend backend, string? first, string? second)
	{
		if (first is not null && second is not null)
		{
			AddIndexer(first, Types.Int32);
			AddIndexer(second, Types.String);
		}
		fixture.AddProperty(bag, "Count", Game.Int32);

		Recover(backend);

		await Assert.That(bag.CustomAttributes.Count).IsEqualTo(0);
	}

	/// <summary>
	/// All other exports stay as they are.
	/// </summary>
	[Test]
	[Arguments(ScriptContentLevel.Level1, false)]
	[Arguments(ScriptContentLevel.Level2, false)]
	[Arguments(ScriptContentLevel.Level3, true)]
	public async Task OnlyLevel3UsesIt(ScriptContentLevel level, bool expected)
	{
		FullConfiguration settings = new();
		settings.ImportSettings.ScriptContentLevel = level;

		bool isUsed = new SampleHandler(settings).Processors.Any(p => p is IndexerRecoveryProcessor);

		await Assert.That(isUsed).IsEqualTo(expected);
	}

	private PropertyDefinition AddIndexer(string name, TypeSignature index)
	{
		MethodSignature signature = MethodSignature.CreateInstance(Types.Int32, [index]);
		MethodDefinition getter = new($"get_{name}", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, signature);
		getter.CilMethodBody = CreateBody(new CilInstruction(CilOpCodes.Ldc_I4_7));
		bag.Methods.Add(getter);
		PropertyDefinition property = new(name, PropertyAttributes.None, PropertySignature.CreateInstance(Types.Int32, [index]));
		property.SetSemanticMethods(getter, null);
		bag.Properties.Add(property);
		return property;
	}

	private TypeDefinition AddUser(MethodDefinition getter)
	{
		TypeDefinition user = fixture.AddType("User", Game.Model.ObjectType.Definition!);
		MethodSignature signature = MethodSignature.CreateStatic(Types.Int32, [Game.Model.GetManagedType(bag).Signature]);
		MethodDefinition first = new("First", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, signature);
		first.CilMethodBody = CreateBody(new CilInstruction(CilOpCodes.Ldarg_0), new CilInstruction(CilOpCodes.Ldc_I4_0), new CilInstruction(CilOpCodes.Callvirt, getter));
		user.Methods.Add(first);
		return user;
	}

	private static CilMethodBody CreateBody(params CilInstruction[] instructions)
	{
		CilMethodBody body = new();
		body.Instructions.AddRange(instructions);
		body.Instructions.Add(new CilInstruction(CilOpCodes.Ret));
		return body;
	}

	private void AddAttribute(string? name)
	{
		TypeReference attribute = new(Game.Scripts, Types.CorLibScope, "System.Reflection", "DefaultMemberAttribute");
		TypeSignature[] parameters = name is null ? [] : [Types.String];
		CustomAttributeSignature signature = name is null ? new() : new(new CustomAttributeArgument(Types.String, name));
		bag.CustomAttributes.Add(new CustomAttribute(new MemberReference(attribute, ".ctor", MethodSignature.CreateInstance(Types.Void, parameters)), signature));
	}

	private IEnumerable<string?> FindNames()
	{
		return bag.CustomAttributes.Select(a => a.Signature!.FixedArguments.Single().Element?.ToString());
	}

	private string Print(TypeDefinition type)
	{
		return fixture.PrintType(Game.Model.GetManagedType(type));
	}

	private void Recover(ScriptingBackend backend)
	{
		SampleManager manager = new(backend);
		manager.Add(Game.ObjectConstructor.Definition.DeclaringModule!.Assembly!);
		manager.Add(Game.Scripts.Assembly!);
		new IndexerRecoveryProcessor().Process(new GameData(new GameBundle(), UnityVersion.Parse("2019.4.26f1"), manager, null));
	}

	private sealed class SampleManager(ScriptingBackend backend) : BaseManager(_ => { })
	{
		public override ScriptingBackend ScriptingBackend => backend;
	}

	private sealed class SampleHandler(FullConfiguration settings) : ExportHandler(settings)
	{
		public IEnumerable<IAssetProcessor> Processors => GetProcessors();
	}
}
