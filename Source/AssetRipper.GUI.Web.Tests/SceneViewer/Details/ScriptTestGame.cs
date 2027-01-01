using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.IO.Writing;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.GUI.Web.Tests.SceneViewer.Details;

/// <summary>
/// The scripts of a small game: the class <c>Shops.HatShop</c> with a class <c>Shelf</c> in it, and <c>Tool</c> in a second assembly.
/// </summary>
/// <remarks>
/// <code>
/// public class HatShop : MonoBehaviour
/// {
/// 	public float price;
/// 	public long id;
/// 	public string title;
/// 	public GameObject door;
/// 	public int[] items;
/// 	public int Count() => 42;
/// 	public float Turn() => -price;
/// 	public class Shelf : MonoBehaviour { public int width; }
/// }
/// </code>
/// </remarks>
internal static class ScriptTestGame
{
	public const string GameAssembly = "Assembly-CSharp";
	public const string OtherAssembly = "Tools";

	/// <summary>
	/// Loads the assemblies.
	/// </summary>
	/// <param name="backend">What the game says about its code.</param>
	/// <param name="damaged">The name of an assembly that can be loaded but not written, or null.</param>
	public static BaseManager CreateManager(ScriptingBackend backend = ScriptingBackend.Mono, string? damaged = null)
	{
		Manager manager = new(backend, damaged);
		AssemblyDefinition library = AssemblyDefinition.FromBytes(Basic.Reference.Assemblies.Net110.ReferenceInfos.SystemRuntime.ImageBytes, createRuntimeContext: false);
		library.Name = "mscorlib";
		library.ManifestModule!.Name = "mscorlib.dll";
		library.Version = new Version(4, 0, 0, 0);
		manager.Add(library);
		new RuntimeContext(DotNetRuntimeInfo.NetCoreApp(10, 0), (bool?)null, library).AddAssembly(library);

		ModuleDefinition game = CreateModule(GameAssembly);
		TypeDefinition unityObject = AddType(game, "UnityEngine", "Object", game.CorLibTypeFactory.Object.Type);
		TypeDefinition gameObject = AddType(game, "UnityEngine", "GameObject", unityObject);
		TypeDefinition monoBehaviour = AddType(game, "UnityEngine", "MonoBehaviour", unityObject);
		TypeDefinition shop = AddType(game, "Shops", "HatShop", monoBehaviour);
		AddField(shop, "price", game.CorLibTypeFactory.Single);
		AddField(shop, "id", game.CorLibTypeFactory.Int64);
		AddField(shop, "title", game.CorLibTypeFactory.String);
		AddField(shop, "door", gameObject.ToTypeSignature());
		AddField(shop, "items", game.CorLibTypeFactory.Int32.MakeSzArrayType());
		MethodDefinition count = new("Count", MethodAttributes.Public | MethodAttributes.HideBySig, MethodSignature.CreateInstance(game.CorLibTypeFactory.Int32));
		count.CilMethodBody = new CilMethodBody();
		count.CilMethodBody.Instructions.Add(CilInstruction.CreateLdcI4(42));
		count.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
		shop.Methods.Add(count);
		MethodDefinition turn = new("Turn", MethodAttributes.Public | MethodAttributes.HideBySig, MethodSignature.CreateInstance(game.CorLibTypeFactory.Single));
		turn.CilMethodBody = new CilMethodBody();
		turn.CilMethodBody.Instructions.Add(CilOpCodes.Ldarg_0);
		turn.CilMethodBody.Instructions.Add(CilOpCodes.Ldfld, shop.Fields[0]);
		turn.CilMethodBody.Instructions.Add(CilOpCodes.Neg);
		turn.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
		shop.Methods.Add(turn);
		TypeDefinition shelf = new(null, "Shelf", TypeAttributes.NestedPublic | TypeAttributes.Class, monoBehaviour);
		AddField(shelf, "width", game.CorLibTypeFactory.Int32);
		shop.NestedTypes.Add(shelf);
		Read(manager, game);

		ModuleDefinition other = CreateModule(OtherAssembly);
		AddField(AddType(other, null, "Tool", other.CorLibTypeFactory.Object.Type), "size", other.CorLibTypeFactory.Int32);
		Read(manager, other);
		return manager;
	}

	/// <summary>
	/// Adds the asset that stands for a class.
	/// </summary>
	public static IMonoScript AddScript(ViewerTestGame game, string @namespace, string name, string assembly = GameAssembly)
	{
		IMonoScript script = game.Assets.CreateMonoScript();
		script.Namespace = @namespace;
		script.ClassName_R = name;
		script.AssemblyName = $"{assembly}.dll";
		return script;
	}

	/// <summary>
	/// Adds a script to an object. Its fields are not read, as after loading a game.
	/// </summary>
	/// <param name="transform">The object.</param>
	/// <param name="script">The script, or null when it is missing.</param>
	/// <param name="manager">The assemblies.</param>
	/// <param name="data">The fields.</param>
	public static IMonoBehaviour AddBehaviour(ITransform transform, IMonoScript? script, IAssemblyManager manager, byte[] data)
	{
		IMonoBehaviour behaviour = ViewerTestGame.AddComponent(transform, ClassIDType.MonoBehaviour, ((ProcessedAssetCollection)transform.Collection).CreateMonoBehaviour());
		behaviour.Enabled = 1;
		behaviour.ScriptP = script;
		behaviour.Structure = new UnloadedStructure(behaviour, manager, data, false);
		return behaviour;
	}

	/// <summary>
	/// The fields of a HatShop as the game stores them.
	/// </summary>
	public static byte[] CreateHatShopData(ITransform transform, float price, long id, string title, ITransform? door, params int[] items)
	{
		using MemoryStream stream = new();
		using AssetWriter writer = new(stream, transform.Collection);
		writer.Write(price);
		writer.Write(id);
		writer.Write(title);
		writer.AlignStream();
		PPtr<IGameObject> pointer = transform.Collection.ForceCreatePPtr(door?.GameObject_C4P);
		writer.Write(pointer.FileID);
		writer.Write(pointer.PathID);
		writer.Write(items.Length);
		foreach (int item in items)
		{
			writer.Write(item);
		}
		return stream.ToArray();
	}

	private static ModuleDefinition CreateModule(string name)
	{
		ModuleDefinition module = new($"{name}.dll", KnownCorLibs.MsCorLib_v4_0_0_0);
		new AssemblyDefinition(name, new Version(0, 0, 0, 0)).Modules.Add(module);
		return module;
	}

	private static TypeDefinition AddType(ModuleDefinition module, string? @namespace, string name, ITypeDefOrRef baseType)
	{
		TypeDefinition type = new(@namespace, name, TypeAttributes.Public | TypeAttributes.Class, baseType);
		module.TopLevelTypes.Add(type);
		return type;
	}

	private static void AddField(TypeDefinition type, string name, TypeSignature fieldType)
	{
		type.Fields.Add(new FieldDefinition(name, FieldAttributes.Public, new FieldSignature(fieldType)));
	}

	private static void Read(BaseManager manager, ModuleDefinition module)
	{
		MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		manager.Read(stream, module.Name!);
	}

	private sealed class Manager(ScriptingBackend backend, string? damaged) : BaseManager(static _ => { }), IAssemblyManager
	{
		public override ScriptingBackend ScriptingBackend => backend;

		Stream IAssemblyManager.GetStreamForAssembly(AssemblyDefinition assembly)
		{
			return assembly.Name == damaged ? throw new InvalidOperationException("Simulated damage.") : GetStreamForAssembly(assembly);
		}
	}
}
