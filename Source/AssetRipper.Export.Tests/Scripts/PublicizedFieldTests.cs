using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.Scripts;

/// <summary>
/// Tests that the setting for publicizing assemblies keeps the script fields of the game's assets.
/// </summary>
/// <remarks>
/// The assemblies are publicized before the data of the assets is read, so a private field that Unity did not store
/// must not look like a stored one afterwards. Every asset with a <c>UnityEvent</c> depends on it: the engine's base class of these events
/// has a private field, which was then expected in the data.
/// </remarks>
internal class PublicizedFieldTests
{
	/// <summary>
	/// The stored fields of the script, in declaration order.
	/// </summary>
	private static readonly int[] Data =
	[
		1, // number
		2, // secret
		3, // opened.calls
		4, 5, // area
		-2, -1, // effect, which is null
		2, 0, // The registry of the referenced objects: its version and its length.
	];

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task FieldsHaveTheValuesOfTheGame(bool publicize)
	{
		VirtualFileSystem project = Export(publicize, out string skipped);

		string asset = ReadFile(project, ".asset");
		using (Assert.Multiple())
		{
			await Assert.That(skipped).IsEqualTo("");
			await Assert.That(asset[asset.IndexOf("m_EditorClassIdentifier:", StringComparison.Ordinal)..].Trim()).IsEqualTo(
				"""
				m_EditorClassIdentifier:
				  number: 1
				  secret: 2
				  opened:
				    calls: 3
				  area:
				    m_XMin: 4
				    m_YMin: 5
				  effect:
				    rid: -2
				  references:
				    version: 2
				    RefIds: []
				""".ReplaceLineEndings("\n"));
		}
	}

	/// <summary>
	/// The editor has to store the same fields as the game, so a field that was private and not stored says so when it is public.
	/// </summary>
	[Test]
	public async Task ScriptsSayWhichPublicFieldsAreNotStored()
	{
		string script = ReadFile(Export(true, out _), "/Door.cs");

		using (Assert.Multiple())
		{
			await Assert.That(script).Matches(@"\{\s+public int number;");
			await Assert.That(script).Matches(@";\s+\[NonSerialized\]\s+public int counter;");
			await Assert.That(script).Matches(@";\s+\[NonSerialized\]\s+public int cached;").Because("an attribute that is there twice does not compile");
			await Assert.That(script).Matches(@";\s+\[SerializeField\]\s+public int secret;");
			await Assert.That(script).Matches(@";\s+\[SerializeReference\]\s+public Effect effect;").Because("[NonSerialized] would lose the object in the editor");
			await Assert.That(Regex.Count(script, "NonSerialized")).IsEqualTo(2);
		}
	}

	/// <summary>
	/// Exports a game with one script and one asset that uses it.
	/// </summary>
	private static VirtualFileSystem Export(bool publicize, out string skipped)
	{
		MonoManager manager = new(_ => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		ModuleDefinition unityEngine = CreateUnityEngine();
		Read(manager, unityEngine);
		Read(manager, CreateGame(unityEngine));

		ProcessedAssetCollection collection = AssetCreator.CreateCollection(new UnityVersion(2022, 3, 62, UnityVersionType.Final));
		IMonoScript script = collection.CreateMonoScript();
		script.Name = "Door";
		script.ClassName_R = "Door";
		script.Namespace = "Game";
		script.AssemblyName = "Assembly-CSharp";
		IMonoBehaviour asset = collection.CreateMonoBehaviour();
		asset.Name = "Front door";
		asset.ScriptP = script;
		byte[] data = Data.SelectMany(BitConverter.GetBytes).ToArray();
		asset.Structure = new UnloadedStructure(asset, manager, new ReadOnlyArraySegment<byte>(data), false);

		FullConfiguration settings = new();
		settings.ProcessingSettings.PublicizeAssemblies = publicize;
		GameData gameData = new((GameBundle)collection.Bundle, collection.Version, manager, null);
		ExportHandler handler = new(settings);
		handler.Process(gameData);
		VirtualFileSystem fileSystem = new();
		handler.Export(gameData, "/output", fileSystem);
		skipped = string.Join('|', SkipReport.ForLoading(gameData.GameBundle).GetItems().Concat(SkipReport.ForExport(gameData.GameBundle).GetItems()).Select(item => item.ToString()));
		return fileSystem;
	}

	private static ModuleDefinition CreateUnityEngine()
	{
		ModuleDefinition module = CreateModule("UnityEngine.CoreModule");
		CorLibTypeFactory types = module.CorLibTypeFactory;
		ITypeDefOrRef systemObject = types.Object.ToTypeDefOrRef();
		TypeDefinition unityObject = AddType(module, systemObject, "UnityEngine", "Object", default);
		AddType(module, unityObject, "UnityEngine", "MonoBehaviour", default);
		AddType(module, new TypeReference(module, types.CorLibScope, "System", "Attribute"), "UnityEngine", "SerializeField", default);
		AddType(module, new TypeReference(module, types.CorLibScope, "System", "Attribute"), "UnityEngine", "SerializeReference", default);

		// Unity stores the private fields of this structure, and no attribute says so.
		TypeDefinition rectangle = AddType(module, new TypeReference(module, types.CorLibScope, "System", "ValueType"), "UnityEngine", "RectInt", TypeAttributes.Sealed | TypeAttributes.SequentialLayout);
		AddField(rectangle, "m_XMin", types.Int32, FieldAttributes.Private);
		AddField(rectangle, "m_YMin", types.Int32, FieldAttributes.Private);
		return module;
	}

	/// <summary>
	/// Creates the script and the types of its fields.
	/// </summary>
	private static ModuleDefinition CreateGame(ModuleDefinition unityEngine)
	{
		ModuleDefinition module = CreateModule("Assembly-CSharp");
		CorLibTypeFactory types = module.CorLibTypeFactory;
		ITypeDefOrRef systemObject = types.Object.ToTypeDefOrRef();

		TypeDefinition effect = AddType(module, systemObject, "Game", "Effect", TypeAttributes.Serializable);
		TypeDefinition doorEvent = AddType(module, systemObject, "Game", "DoorEvent", TypeAttributes.Serializable);
		AddField(doorEvent, "calls", types.Int32, FieldAttributes.Public);
		AddField(doorEvent, "dirty", types.Int32, FieldAttributes.Private);

		TypeDefinition script = AddType(module, Import("MonoBehaviour"), "Game", "Door", default);
		AddField(script, "number", types.Int32, FieldAttributes.Public);
		AddField(script, "counter", types.Int32, FieldAttributes.Private);
		AddField(script, "cached", types.Int32, FieldAttributes.Private | FieldAttributes.NotSerialized);
		AddAttribute(AddField(script, "secret", types.Int32, FieldAttributes.Private), Import("SerializeField"));
		AddField(script, "opened", doorEvent.ToTypeSignature(false), FieldAttributes.Public);
		AddField(script, "area", Import("RectInt").ToTypeSignature(true), FieldAttributes.Public);
		AddAttribute(AddField(script, "effect", effect.ToTypeSignature(false), FieldAttributes.Private), Import("SerializeReference"));
		return module;

		ITypeDefOrRef Import(string name) => module.DefaultImporter.ImportType(unityEngine.TopLevelTypes.Single(type => type.Name == name));
	}

	private static ModuleDefinition CreateModule(string name)
	{
		AssemblyDefinition assembly = new(name, new Version(0, 0, 0, 0));
		ModuleDefinition module = new(name + ".dll", KnownCorLibs.MsCorLib_v4_0_0_0);
		assembly.Modules.Add(module);
		return module;
	}

	private static TypeDefinition AddType(ModuleDefinition module, ITypeDefOrRef baseType, string @namespace, string name, TypeAttributes attributes)
	{
		TypeDefinition type = new(@namespace, name, TypeAttributes.Public | attributes, baseType);
		module.TopLevelTypes.Add(type);
		if (!type.IsSealed)
		{
			MethodDefinition constructor = new(".ctor", MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));
			constructor.CilMethodBody = new CilMethodBody();
			constructor.CilMethodBody.Instructions.Add(CilOpCodes.Ldarg_0);
			constructor.CilMethodBody.Instructions.Add(CilOpCodes.Call, baseType.CreateMemberReference(".ctor", constructor.Signature!));
			constructor.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
			type.Methods.Add(constructor);
		}
		return type;
	}

	private static FieldDefinition AddField(TypeDefinition type, string name, TypeSignature fieldType, FieldAttributes attributes)
	{
		FieldDefinition field = new(name, attributes, fieldType);
		type.Fields.Add(field);
		return field;
	}

	private static void AddAttribute(FieldDefinition field, ITypeDefOrRef attribute)
	{
		MemberReference constructor = attribute.CreateMemberReference(".ctor", MethodSignature.CreateInstance(field.DeclaringModule!.CorLibTypeFactory.Void));
		field.CustomAttributes.Add(new CustomAttribute(constructor, new CustomAttributeSignature()));
	}

	private static void Read(MonoManager manager, ModuleDefinition module)
	{
		MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		manager.Read(stream, module.Name!);
	}

	private static string ReadFile(VirtualFileSystem fileSystem, string ending)
	{
		string path = fileSystem.Directory.EnumerateFiles("/output", "*", SearchOption.AllDirectories).Single(file => file.EndsWith(ending, StringComparison.Ordinal) && !file.Contains("ProjectSettings", StringComparison.Ordinal));
		return fileSystem.File.ReadAllText(path).ReplaceLineEndings("\n");
	}
}
