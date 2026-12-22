using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.Scripts.AssemblyDefinitions;
using GenericParameter = AsmResolver.DotNet.GenericParameter;

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// Tests which assemblies <see cref="AttributeArgumentReferences"/> finds in the arguments of custom attributes.
/// </summary>
internal class AttributeArgumentReferencesTests
{
	private const string LibraryAssembly = "Game.Library";

	private readonly ModuleDefinition module;
	private readonly CorLibTypeFactory types;
	private readonly TypeSignature systemType;

	public AttributeArgumentReferencesTests()
	{
		module = new ModuleDefinition("Game.Features.dll", KnownCorLibs.NetStandard_v2_0_0_0);
		AssemblyDefinition assembly = new("Game.Features", new Version(0, 0, 0, 0));
		assembly.Modules.Add(module);
		types = module.CorLibTypeFactory;
		systemType = new TypeReference(module, types.CorLibScope, "System", "Type").ToTypeSignature(false);
	}

	[Test]
	public async Task TypeIsFound()
	{
		AddAttribute(module, new CustomAttributeArgument(systemType, CreateType(LibraryAssembly, "Widget", false)));

		await Assert.That(FindGameAssemblies()).IsEquivalentTo([LibraryAssembly]);
	}

	[Test]
	public async Task TypeInAnArrayIsFound()
	{
		AddAttribute(module, new CustomAttributeArgument(systemType.MakeSzArrayType(), types.String, CreateType(LibraryAssembly, "Widget", false)));

		await Assert.That(FindGameAssemblies()).IsEquivalentTo([LibraryAssembly]);
	}

	[Test]
	public async Task EveryPartOfAGenericTypeIsFound()
	{
		TypeSignature element = CreateType(LibraryAssembly, "Widget", false).MakeSzArrayType();
		TypeReference pool = new(module, new AssemblyReference("Game.Pools", new Version(0, 0, 0, 0)), "Game", "Pool`1");
		AddAttribute(module, new CustomAttributeArgument(systemType, new GenericInstanceTypeSignature(pool, false, [element])));

		await Assert.That(FindGameAssemblies()).IsEquivalentTo([LibraryAssembly, "Game.Pools"]);
	}

	[Test]
	public async Task EnumPassedAsAnObjectIsFound()
	{
		AddAttribute(module, new CustomAttributeArgument(types.Object, new BoxedArgument(CreateType(LibraryAssembly, "Mode", true), 1)));

		await Assert.That(FindGameAssemblies()).IsEquivalentTo([LibraryAssembly]);
	}

	[Test]
	public async Task EnumInAnObjectArrayIsFound()
	{
		BoxedArgument text = new(types.String, "text");
		BoxedArgument mode = new(CreateType(LibraryAssembly, "Mode", true), 1);
		AddAttribute(module, new CustomAttributeArgument(types.Object.MakeSzArrayType(), text, mode));

		await Assert.That(FindGameAssemblies()).IsEquivalentTo([LibraryAssembly]);
	}

	[Test]
	public async Task EnumOfANamedArgumentIsFound()
	{
		TypeSignature mode = CreateType(LibraryAssembly, "Mode", true);
		CustomAttributeNamedArgument argument = new(CustomAttributeArgumentMemberType.Property, "Mode", mode, new CustomAttributeArgument(mode, 1));
		AddAttribute(module, new CustomAttributeSignature([], [argument]));

		await Assert.That(FindGameAssemblies()).IsEquivalentTo([LibraryAssembly]);
	}

	[Test]
	public async Task ArgumentsWithoutTypesOfOtherAssembliesFindNothing()
	{
		TypeDefinition own = new("Game", "Own", TypeAttributes.Public | TypeAttributes.Class, types.Object.Type);
		module.TopLevelTypes.Add(own);
		AddAttribute(module, new CustomAttributeArgument(systemType, own.ToTypeSignature(false)));
		AddAttribute(module, new CustomAttributeArgument(systemType, (object?)null));
		AddAttribute(module, new CustomAttributeArgument(types.String, "Game.Widget, Game.Library"));
		AddAttribute(module, new CustomAttributeSignature());

		await Assert.That(FindGameAssemblies()).IsEmpty();
	}

	[Test]
	public async Task AttributesOfEveryMemberAreRead()
	{
		TypeDefinition type = new("Game", "Feature", TypeAttributes.Public | TypeAttributes.Class, types.Object.Type);
		module.TopLevelTypes.Add(type);
		TypeDefinition nested = new(null, "Nested", TypeAttributes.NestedPublic | TypeAttributes.Class, types.Object.Type);
		type.NestedTypes.Add(nested);
		GenericParameter typeParameter = new("T");
		type.GenericParameters.Add(typeParameter);
		FieldDefinition field = new("field", FieldAttributes.Public, types.Int32);
		type.Fields.Add(field);
		MethodDefinition method = new("Method", MethodAttributes.Public, MethodSignature.CreateInstance(types.Void, 1, [types.Int32]));
		type.Methods.Add(method);
		GenericParameter methodParameter = new("TMethod");
		method.GenericParameters.Add(methodParameter);
		ParameterDefinition parameter = new(1, "parameter", default);
		method.ParameterDefinitions.Add(parameter);
		PropertyDefinition property = new("Property", default, PropertySignature.CreateInstance(types.Int32));
		type.Properties.Add(property);
		EventDefinition @event = new("Event", default, types.Object.Type);
		type.Events.Add(@event);

		(string AssemblyName, IHasCustomAttribute Member)[] members =
		[
			("Used.By.Assembly", module.Assembly!),
			("Used.By.Module", module),
			("Used.By.Type", type),
			("Used.By.Nested", nested),
			("Used.By.TypeParameter", typeParameter),
			("Used.By.Field", field),
			("Used.By.Method", method),
			("Used.By.MethodParameter", methodParameter),
			("Used.By.Parameter", parameter),
			("Used.By.Property", property),
			("Used.By.Event", @event),
		];
		foreach ((string assemblyName, IHasCustomAttribute member) in members)
		{
			AddAttribute(member, new CustomAttributeArgument(systemType, CreateType(assemblyName, "Widget", false)));
		}

		await Assert.That(FindGameAssemblies()).IsEquivalentTo(members.Select(pair => pair.AssemblyName));
	}

	/// <summary>
	/// The assemblies that are found, without the framework, which every attribute uses.
	/// </summary>
	private List<string> FindGameAssemblies()
	{
		string framework = types.CorLibScope.Name!;
		return AttributeArgumentReferences.Find(module.Assembly!).Where(name => name != framework).ToList();
	}

	private TypeSignature CreateType(string assemblyName, string name, bool isValueType)
	{
		AssemblyReference assembly = new(assemblyName, new Version(0, 0, 0, 0));
		return new TypeReference(module, assembly, "Game", name).ToTypeSignature(isValueType);
	}

	private void AddAttribute(IHasCustomAttribute member, CustomAttributeArgument argument)
	{
		AddAttribute(member, new CustomAttributeSignature(argument));
	}

	private void AddAttribute(IHasCustomAttribute member, CustomAttributeSignature signature)
	{
		TypeReference attribute = new(module, new AssemblyReference("Game.Attributes", new Version(0, 0, 0, 0)), "Game", "TrackedAttribute");
		MemberReference constructor = attribute.CreateMemberReference(".ctor", MethodSignature.CreateInstance(types.Void));
		member.CustomAttributes.Add(new CustomAttribute(constructor, signature));
	}
}
