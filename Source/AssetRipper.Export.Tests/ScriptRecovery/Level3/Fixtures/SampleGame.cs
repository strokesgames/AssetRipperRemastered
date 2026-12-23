using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using GenericParameter = AsmResolver.DotNet.GenericParameter;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// The metadata of a very small game: a core library with the primitive types and one script assembly.
/// </summary>
/// <remarks>
/// <code>
/// class Entity { public Entity() { } }
/// class Unit : Entity
/// {
///     public int health; public bool alive; public short level; public float speed; public string name; public Unit target; public Point position;
///     public static int count;
///     public Unit() { }
///     public int GetHealth(); public void SetHealth(int value); public void Attack(Unit other); public Unit Spawn(); public string Describe();
///     public virtual void Tick(); public bool IsAlive(); public void Enlist(); public static int GetCount(); public void AddTo(ref int total);
///     public Point Locate(); public void MoveTo(Point point); public void Turn(Spot spot); public static Spot GetSpot(Unit unit);
/// }
/// static class Registry { public static Unit current; public static int size; static Registry(); public static void Register(Unit unit); }
/// static class Battle
/// {
///     public static int Smaller(int value, int limit); public static void Strike(Unit unit); public static int Score(Unit unit, bool half);
///     public static bool AnyAlive(Unit first, Unit second); public static void Clear(bool all); public static int Sum(int count);
///     public static int TotalHealth(Unit first);
///     public static int Repeat(Unit unit, int count);
/// }
/// struct Point { public int X; public int Y; public int GetX(); }
/// struct Spot { public Point place; public float angle; public Unit owner; }
/// [StructLayout(LayoutKind.Explicit)] struct Overlay { public int Number; public float Real; }
/// enum Mode : byte { }
/// class Box&lt;T&gt; { public T value; public T Get(); public U Convert&lt;U&gt;(T input); }
/// </code>
/// Every member is a definition, as in the assemblies that Cpp2IL creates.
/// </remarks>
internal sealed class SampleGame
{
	private static readonly string[] Primitives =
	[
		"Void", "Boolean", "Char", "SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "IntPtr", "UIntPtr", "Single", "Double",
	];

	private readonly ModuleDefinition core;
	private readonly ModuleDefinition scripts;

	/// <summary>
	/// The model of the game.
	/// </summary>
	public ManagedModel Model { get; }

	/// <summary>
	/// The module of the script assembly.
	/// </summary>
	public ModuleDefinition Scripts => scripts;

	public ManagedType Int32 => Model.GetManagedType(scripts.CorLibTypeFactory.Int32);
	public ManagedType Boolean => Model.GetManagedType(scripts.CorLibTypeFactory.Boolean);
	public ManagedType Byte => Model.GetManagedType(scripts.CorLibTypeFactory.Byte);
	public ManagedType Int64 => Model.GetManagedType(scripts.CorLibTypeFactory.Int64);
	public ManagedType Single => Model.GetManagedType(scripts.CorLibTypeFactory.Single);
	public ManagedType Unit => FindType("Unit");
	public ManagedType Registry => FindType("Registry");
	public ManagedType Point => FindType("Point");
	public ManagedMethod ObjectConstructor => Model.GetManagedMethod(Model.ObjectType.Definition!.Methods.Single(m => m.IsConstructor));

	public SampleGame()
	{
		AssemblyDefinition coreAssembly = new("mscorlib", new Version(4, 0, 0, 0));
		core = new ModuleDefinition("mscorlib.dll", (AssemblyReference?)null);
		coreAssembly.Modules.Add(core);
		AddCoreTypes();

		AssemblyDefinition scriptAssembly = new("Assembly-CSharp", new Version(0, 0, 0, 0));
		scripts = new ModuleDefinition("Assembly-CSharp.dll", new AssemblyReference(coreAssembly));
		scriptAssembly.Modules.Add(scripts);
		AddScriptTypes();

		RuntimeContext context = new(DotNetRuntimeInfo.NetFramework(4, 0), (bool?)null, coreAssembly);
		context.AddAssembly(coreAssembly);
		context.AddAssembly(scriptAssembly);
		Model = new ManagedModel(context);
	}

	/// <summary>
	/// A type of the class library by its name.
	/// </summary>
	public ManagedType FindSystemType(string name)
	{
		return Model.GetManagedType(core.TopLevelTypes.Single(t => t.Name == name));
	}

	/// <summary>
	/// A type of the script assembly by its name.
	/// </summary>
	public ManagedType FindType(string name)
	{
		return Model.GetManagedType(scripts.TopLevelTypes.Single(t => t.Name == name));
	}

	/// <summary>
	/// A field by the names of its type and itself.
	/// </summary>
	public ManagedField FindField(string type, string name)
	{
		ManagedType owner = FindType(type);
		return Model.GetManagedField(owner, owner.Definition!.Fields.Single(f => f.Name == name));
	}

	/// <summary>
	/// A method by the names of its type and itself.
	/// </summary>
	public ManagedMethod FindMethod(string type, string name)
	{
		return Model.GetManagedMethod(FindType(type).Definition!.Methods.Single(m => m.Name == name));
	}

	/// <summary>
	/// Adds <c>System.Threading.Monitor</c> with the methods that a <c>lock</c> statement calls.
	/// </summary>
	public (ManagedMethod Enter, ManagedMethod Exit) AddMonitor()
	{
		CorLibTypeFactory types = core.CorLibTypeFactory;
		TypeDefinition monitor = AddType(core, "System.Threading", "Monitor", Model.ObjectType.Definition);
		MethodDefinition enter = AddMethod(monitor, "Enter", false, types.Void, types.Object, types.Boolean.MakeByReferenceType());
		MethodDefinition exit = AddMethod(monitor, "Exit", false, types.Void, types.Object);
		return (Model.GetManagedMethod(enter), Model.GetManagedMethod(exit));
	}

	/// <summary>
	/// Adds <c>System.Math</c> and <c>UnityEngine.Mathf</c> with some of the methods that IL2CPP replaces by C functions, and one method
	/// each that it does not replace. <c>Math</c> has a static constructor.
	/// </summary>
	/// <returns>The module of the assembly of Unity.</returns>
	public ModuleDefinition AddNumberMethods()
	{
		CorLibTypeFactory types = core.CorLibTypeFactory;
		TypeDefinition math = AddType(core, "System", "Math", Model.ObjectType.Definition);
		AddMethod(math, ".cctor", false, types.Void);
		AddMethod(math, "Abs", false, types.Double, types.Double);
		AddMethod(math, "Abs", false, types.Single, types.Single);
		AddMethod(math, "Abs", false, types.Int32, types.Int32);
		foreach (string name in new[] { "Sqrt", "Floor", "Ceiling", "Round", "Sin", "Log" })
		{
			AddMethod(math, name, false, types.Double, types.Double);
		}
		AddMethod(math, "Log", false, types.Double, types.Double, types.Double);
		AddMethod(math, "Pow", false, types.Double, types.Double, types.Double);

		AssemblyDefinition engineAssembly = new("UnityEngine.CoreModule", new Version(0, 0, 0, 0));
		ModuleDefinition engine = new("UnityEngine.CoreModule.dll", new AssemblyReference(core.Assembly!));
		engineAssembly.Modules.Add(engine);
		CorLibTypeFactory engineTypes = engine.CorLibTypeFactory;
		TypeDefinition mathf = AddType(engine, "UnityEngine", "Mathf", new TypeReference(engine, engineTypes.CorLibScope, "System", "ValueType"));
		foreach (string name in new[] { "Abs", "Sqrt", "Floor", "Ceil", "Round", "Sin", "Sign" })
		{
			AddMethod(mathf, name, false, engineTypes.Single, engineTypes.Single);
		}
		AddMethod(mathf, "Pow", false, engineTypes.Single, engineTypes.Single, engineTypes.Single);
		Model.Context.AddAssembly(engineAssembly);
		return engine;
	}

	private void AddCoreTypes()
	{
		TypeDefinition systemObject = AddType(core, "System", "Object", null);
		TypeDefinition valueType = AddType(core, "System", "ValueType", systemObject);
		AddType(core, "System", "Enum", valueType);
		AddType(core, "System", "Array", systemObject);
		AddType(core, "System", "String", systemObject);
		TypeDefinition exception = AddType(core, "System", "Exception", systemObject);
		AddType(core, "System", "FormatException", exception);
		AddType(core, "System", "OverflowException", exception);
		foreach (string name in Primitives)
		{
			AddType(core, "System", name, valueType);
		}
		// The types of a core library are looked up in the library itself, so they have to be there before they are used.
		AddMethod(systemObject, ".ctor", true, core.CorLibTypeFactory.Void);
	}

	private void AddScriptTypes()
	{
		CorLibTypeFactory types = scripts.CorLibTypeFactory;
		TypeReference systemObject = new(scripts, types.CorLibScope, "System", "Object");
		TypeReference valueType = new(scripts, types.CorLibScope, "System", "ValueType");
		TypeReference systemEnum = new(scripts, types.CorLibScope, "System", "Enum");

		TypeDefinition point = AddType(scripts, null, "Point", valueType);
		AddField(point, "X", types.Int32);
		AddField(point, "Y", types.Int32);
		AddMethod(point, "GetX", true, types.Int32);

		TypeDefinition overlay = AddType(scripts, null, "Overlay", valueType);
		overlay.IsExplicitLayout = true;
		AddField(overlay, "Number", types.Int32);
		AddField(overlay, "Real", types.Single);

		TypeDefinition mode = AddType(scripts, null, "Mode", systemEnum);
		AddField(mode, "value__", types.Byte);

		TypeDefinition entity = AddType(scripts, null, "Entity", systemObject);
		AddMethod(entity, ".ctor", true, types.Void);

		TypeDefinition unit = AddType(scripts, null, "Unit", entity);
		TypeSignature unitType = unit.ToTypeSignature();
		AddField(unit, "health", types.Int32);
		AddField(unit, "alive", types.Boolean);
		AddField(unit, "level", types.Int16);
		AddField(unit, "speed", types.Single);
		AddField(unit, "name", types.String);
		AddField(unit, "target", unitType);
		AddField(unit, "position", point.ToTypeSignature());
		AddField(unit, "count", types.Int32, true);
		AddMethod(unit, ".ctor", true, types.Void);
		AddMethod(unit, "GetHealth", true, types.Int32);
		AddMethod(unit, "SetHealth", true, types.Void, types.Int32);
		AddMethod(unit, "Attack", true, types.Void, unitType);
		AddMethod(unit, "Spawn", true, unitType);
		AddMethod(unit, "Describe", true, types.String);
		AddMethod(unit, "Tick", true, types.Void).Attributes |= MethodAttributes.Virtual | MethodAttributes.NewSlot;
		AddMethod(unit, "IsAlive", true, types.Boolean);
		AddMethod(unit, "Enlist", true, types.Void);
		AddMethod(unit, "GetCount", false, types.Int32);
		AddMethod(unit, "AddTo", true, types.Void, types.Int32.MakeByReferenceType());

		TypeDefinition spot = AddType(scripts, null, "Spot", valueType);
		AddField(spot, "place", point.ToTypeSignature());
		AddField(spot, "angle", types.Single);
		AddField(spot, "owner", unitType);
		AddMethod(unit, "Locate", true, point.ToTypeSignature());
		AddMethod(unit, "MoveTo", true, types.Void, point.ToTypeSignature());
		AddMethod(unit, "Turn", true, types.Void, spot.ToTypeSignature());
		AddMethod(unit, "GetSpot", false, spot.ToTypeSignature(), unitType);

		TypeDefinition registry = AddType(scripts, null, "Registry", systemObject);
		AddField(registry, "current", unitType, true);
		AddField(registry, "size", types.Int32, true);
		AddMethod(registry, ".cctor", false, types.Void);
		AddMethod(registry, "Register", false, types.Void, unitType);

		TypeDefinition battle = AddType(scripts, null, "Battle", systemObject);
		AddMethod(battle, "Smaller", false, types.Int32, types.Int32, types.Int32);
		AddMethod(battle, "Strike", false, types.Void, unitType);
		AddMethod(battle, "Score", false, types.Int32, unitType, types.Boolean);
		AddMethod(battle, "AnyAlive", false, types.Boolean, unitType, unitType);
		AddMethod(battle, "Clear", false, types.Void, types.Boolean);
		AddMethod(battle, "Sum", false, types.Int32, types.Int32);
		AddMethod(battle, "TotalHealth", false, types.Int32, unitType);
		AddMethod(battle, "Repeat", false, types.Int32, unitType, types.Int32);

		TypeDefinition box = AddType(scripts, null, "Box`1", systemObject);
		box.GenericParameters.Add(new GenericParameter("T"));
		GenericParameterSignature typeParameter = new(GenericParameterType.Type, 0);
		GenericParameterSignature methodParameter = new(GenericParameterType.Method, 0);
		AddField(box, "value", typeParameter);
		AddMethod(box, "Get", true, typeParameter);
		MethodDefinition convert = AddMethod(box, "Convert", true, methodParameter, typeParameter);
		convert.GenericParameters.Add(new GenericParameter("U"));
		convert.Signature!.GenericParameterCount = 1;
		convert.Signature.IsGeneric = true;
	}

	private static TypeDefinition AddType(ModuleDefinition module, string? @namespace, string name, ITypeDefOrRef? baseType)
	{
		TypeDefinition type = new(@namespace, name, TypeAttributes.Public, baseType);
		module.TopLevelTypes.Add(type);
		return type;
	}

	private static void AddField(TypeDefinition type, string name, TypeSignature fieldType, bool isStatic = false)
	{
		FieldAttributes attributes = isStatic ? FieldAttributes.Public | FieldAttributes.Static : FieldAttributes.Public;
		type.Fields.Add(new FieldDefinition(name, attributes, new FieldSignature(fieldType)));
	}

	/// <summary>
	/// Adds <c>ToString</c> to <see cref="object"/> and <see cref="Enum"/>, unless it is there.
	/// </summary>
	/// <returns>The methods.</returns>
	public (ManagedMethod OfObject, ManagedMethod OfEnum) AddTextMethods()
	{
		TypeDefinition systemObject = Model.ObjectType.Definition!;
		TypeDefinition systemEnum = Model.GetBaseType(FindType("Mode"))!.Definition!;
		if (systemEnum.Methods.Count == 0)
		{
			AddMethod(systemObject, "ToString", true, Model.StringType.Signature).Attributes |= MethodAttributes.Virtual | MethodAttributes.NewSlot;
			AddMethod(systemEnum, "ToString", true, Model.StringType.Signature).Attributes |= MethodAttributes.Virtual;
		}
		return (Model.GetManagedMethod(systemObject.Methods.Single(m => m.Name == "ToString")), Model.GetManagedMethod(systemEnum.Methods.Single()));
	}

	private static MethodDefinition AddMethod(TypeDefinition type, string name, bool isInstance, TypeSignature returnType, params TypeSignature[] parameters)
	{
		MethodAttributes attributes = MethodAttributes.Public | MethodAttributes.HideBySig;
		if (!isInstance)
		{
			attributes |= MethodAttributes.Static;
		}
		if (name.StartsWith('.'))
		{
			attributes |= MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName;
		}
		MethodSignature signature = isInstance ? MethodSignature.CreateInstance(returnType, parameters) : MethodSignature.CreateStatic(returnType, parameters);
		MethodDefinition method = new(name, attributes, signature);
		type.Methods.Add(method);
		return method;
	}
}
