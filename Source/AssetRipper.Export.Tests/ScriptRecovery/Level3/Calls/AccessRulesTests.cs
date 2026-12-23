using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

internal class AccessRulesTests
{
	private readonly EmissionFixture fixture = new();
	private readonly AccessRules rules;
	private readonly TypeDefinition entity;
	private readonly TypeDefinition nested;

	/// <summary>
	/// A method of <c>Entity</c>, which declares the members.
	/// </summary>
	private readonly ManagedMethod inEntity;

	/// <summary>
	/// A method of a type nested in <c>Entity</c>.
	/// </summary>
	private readonly ManagedMethod inNested;

	/// <summary>
	/// A method of <c>Unit</c>, which derives from <c>Entity</c>.
	/// </summary>
	private readonly ManagedMethod inUnit;

	/// <summary>
	/// A method of an unrelated type of the same assembly.
	/// </summary>
	private readonly ManagedMethod inRegistry;

	/// <summary>
	/// A method of another assembly, in a type that derives from <c>Entity</c>.
	/// </summary>
	private readonly ManagedMethod inPlugin;

	private SampleGame Game => fixture.Game;

	private TypeDefinition SystemObject => Game.Model.ObjectType.Definition!;

	public AccessRulesTests()
	{
		rules = new AccessRules(Game.Model);
		entity = Game.FindType("Entity").Definition!;
		nested = fixture.AddType("Part", SystemObject, TypeAttributes.NestedPrivate, entity);
		AssemblyDefinition assembly = new("Plugin", new Version(0, 0, 0, 0));
		ModuleDefinition module = new("Plugin.dll", new AssemblyReference(SystemObject.DeclaringModule!.Assembly!));
		assembly.Modules.Add(module);
		Game.Model.Context.AddAssembly(assembly);
		TypeDefinition plugin = new(null, "PluginEntity", TypeAttributes.Public, module.DefaultImporter.ImportType(entity));
		module.TopLevelTypes.Add(plugin);
		inEntity = AddCaller(entity);
		inNested = AddCaller(nested);
		inUnit = AddCaller(Game.Unit.Definition!);
		inRegistry = AddCaller(Game.Registry.Definition!);
		inPlugin = AddCaller(plugin);
	}

	[Test]
	[Arguments(FieldAttributes.Public, true, true, true, true, true)]
	[Arguments(FieldAttributes.FamilyOrAssembly, true, true, true, true, true)]
	[Arguments(FieldAttributes.Assembly, true, true, true, true, false)]
	[Arguments(FieldAttributes.Family, true, true, true, false, true)]
	[Arguments(FieldAttributes.FamilyAndAssembly, true, true, true, false, false)]
	[Arguments(FieldAttributes.Private, true, true, false, false, false)]
	[Arguments(FieldAttributes.PrivateScope, false, false, false, false, false)]
	public async Task StaticMembersFollowTheirAccessibility(FieldAttributes attributes, bool own, bool nestedType, bool derived, bool sameAssembly, bool otherAssembly)
	{
		ManagedField field = fixture.AddField(entity, "secret", Game.Int32, attributes | FieldAttributes.Static);
		ManagedMethod method = fixture.AddMethod(entity, "Hide", (MethodAttributes)attributes | MethodAttributes.Static, null);

		using (Assert.Multiple())
		{
			foreach ((ManagedMethod from, bool expected) in new[] { (inEntity, own), (inNested, nestedType), (inUnit, derived), (inRegistry, sameAssembly), (inPlugin, otherAssembly) })
			{
				await Assert.That(rules.CanAccess(from, field, null)).IsEqualTo(expected).Because(from.ToString());
				await Assert.That(rules.CanAccess(from, method, null)).IsEqualTo(expected).Because(from.ToString());
			}
		}
	}

	/// <summary>
	/// A derived class can use a protected member of its own objects, but not of every object of the base class.
	/// </summary>
	[Test]
	public async Task ProtectedMembersNeedAnObjectOfTheRightType()
	{
		ManagedField field = fixture.AddField(entity, "energy", Game.Int32, FieldAttributes.Family);
		ManagedType elite = Game.Model.GetManagedType(fixture.AddType("Elite", Game.Unit.Definition!));
		ManagedMethod inUnitPart = AddCaller(fixture.AddType("UnitPart", SystemObject, TypeAttributes.NestedPublic, Game.Unit.Definition));

		using (Assert.Multiple())
		{
			await Assert.That(rules.CanAccess(inUnit, field, Game.Unit)).IsTrue();
			await Assert.That(rules.CanAccess(inUnit, field, elite)).IsTrue();
			await Assert.That(rules.CanAccess(inUnit, field, Game.FindType("Entity"))).IsFalse();
			await Assert.That(rules.CanAccess(inUnitPart, field, Game.Unit)).IsTrue();
			await Assert.That(rules.CanAccess(inEntity, field, Game.FindType("Entity"))).IsTrue();
		}
	}

	[Test]
	public async Task TypesFollowTheTypesAroundThem()
	{
		ManagedType part = Game.Model.GetManagedType(nested);
		ManagedType inner = Game.Model.GetManagedType(fixture.AddType("Inner", SystemObject, TypeAttributes.NestedPublic, nested));
		ManagedType hidden = Game.Model.GetManagedType(fixture.AddType("Hidden", SystemObject, TypeAttributes.NotPublic));
		ManagedType boxOfPart = Game.Model.GetManagedType(Game.FindType("Box`1").Definition!.MakeGenericInstanceType(false, [part.Signature]));

		using (Assert.Multiple())
		{
			await Assert.That(rules.CanAccess(inEntity, part)).IsTrue();
			await Assert.That(rules.CanAccess(inUnit, part)).IsFalse();
			await Assert.That(rules.CanAccess(inUnit, inner)).IsFalse().Because("it is public in a private type");
			await Assert.That(rules.CanAccess(inUnit, Game.Model.GetArrayType(part))).IsFalse();
			await Assert.That(rules.CanAccess(inUnit, boxOfPart)).IsFalse();
			await Assert.That(rules.CanAccess(inEntity, boxOfPart)).IsTrue();
			await Assert.That(rules.CanAccess(inUnit, hidden)).IsTrue();
			await Assert.That(rules.CanAccess(inPlugin, hidden)).IsFalse();
		}
	}

	/// <summary>
	/// An exported project is not signed, so a friend with a public key is not the assembly of the project.
	/// </summary>
	[Test]
	[Arguments("Plugin", true)]
	[Arguments("plugin", true)]
	[Arguments("Other", false)]
	[Arguments("Plugin, PublicKey=002400000480000094", false)]
	public async Task FriendsSeeInternalMembers(string friend, bool expected)
	{
		ManagedField field = fixture.AddField(entity, "secret", Game.Int32, FieldAttributes.Assembly | FieldAttributes.Static);
		CorLibTypeFactory types = Game.Scripts.CorLibTypeFactory;
		TypeReference attribute = new(Game.Scripts, types.CorLibScope, "System.Runtime.CompilerServices", "InternalsVisibleToAttribute");
		MemberReference constructor = attribute.CreateMemberReference(".ctor", MethodSignature.CreateInstance(types.Void, [types.String]));
		CustomAttributeSignature signature = new([new CustomAttributeArgument(types.String, friend)]);
		Game.Scripts.Assembly!.CustomAttributes.Add(new CustomAttribute(constructor, signature));

		await Assert.That(rules.CanAccess(inPlugin, field, null)).IsEqualTo(expected);
	}

	[Test]
	public async Task GeneratedMembersBelongToGeneratedCode()
	{
		ManagedField backing = fixture.AddField(entity, "<Rank>k__BackingField", Game.Int32);
		ManagedMethod getter = fixture.AddMethod(entity, "get_Rank", MethodAttributes.Public, Game.Int32);
		ManagedMethod otherGetter = fixture.AddMethod(entity, "get_Name", MethodAttributes.Public, Game.Int32);
		TypeDefinition closure = fixture.AddType("<>c__DisplayClass1_0", SystemObject, TypeAttributes.NestedPrivate, entity);
		ManagedField captured = fixture.AddField(closure, "threshold", Game.Int32);
		ManagedMethod lambda = fixture.AddMethod(closure, "<Run>b__0", MethodAttributes.Assembly, null);

		using (Assert.Multiple())
		{
			await Assert.That(rules.IsCompilerGenerated(inEntity, backing)).IsTrue();
			await Assert.That(rules.IsCompilerGenerated(getter, backing)).IsFalse();
			await Assert.That(rules.IsCompilerGenerated(otherGetter, backing)).IsTrue();
			await Assert.That(rules.IsCompilerGenerated(lambda, backing)).IsTrue().Because("the source of a lambda is in the method around it");
			await Assert.That(rules.IsCompilerGenerated(inEntity, captured)).IsTrue();
			await Assert.That(rules.IsCompilerGenerated(lambda, captured)).IsFalse();
			await Assert.That(rules.IsCompilerGenerated(inEntity, lambda)).IsTrue();
			await Assert.That(rules.IsCompilerGenerated(lambda, lambda)).IsFalse();
			await Assert.That(rules.IsCompilerGenerated(inEntity, getter)).IsFalse();
		}
	}

	[Test]
	public async Task SomeMethodsHaveNoNameInTheSource()
	{
		ManagedMethod finalizer = fixture.AddMethod(entity, "Finalize", MethodAttributes.Family | MethodAttributes.Virtual, null);
		ManagedMethod implementation = fixture.AddMethod(entity, "System.IDisposable.Dispose", MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.Final, null);

		using (Assert.Multiple())
		{
			await Assert.That(rules.IsCompilerGenerated(inEntity, finalizer)).IsTrue();
			await Assert.That(rules.IsCompilerGenerated(fixture.AddMethod(Game.Unit.Definition!, "Finalize", MethodAttributes.Family | MethodAttributes.Virtual, null), finalizer)).IsFalse().Because("a destructor calls the one of the base class");
			await Assert.That(rules.IsCompilerGenerated(finalizer, finalizer)).IsTrue();
			await Assert.That(rules.IsCompilerGenerated(inEntity, implementation)).IsTrue().Because("only the interface can call it");
			await Assert.That(rules.IsCompilerGenerated(inEntity, Game.FindMethod("Registry", ".cctor"))).IsTrue();
			await Assert.That(rules.IsCompilerGenerated(inEntity, Game.FindMethod("Unit", ".ctor"))).IsFalse();
		}
	}

	private ManagedMethod AddCaller(TypeDefinition type)
	{
		return fixture.AddMethod(type, "Caller", MethodAttributes.Public, null);
	}
}
