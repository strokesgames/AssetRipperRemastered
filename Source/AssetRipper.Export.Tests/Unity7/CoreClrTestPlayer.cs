using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.Streams.Smart;

namespace AssetRipper.Export.Tests.Unity7;

/// <summary>
/// Builds the folder layouts of Windows players in a <see cref="VirtualFileSystem"/>, with small assemblies shaped like those of Unity 7 CoreCLR players.
/// </summary>
/// <remarks>
/// As in the real class library, System.Private.CoreLib defines System.Object, and mscorlib and System.Runtime only forward to it.
/// The game assembly references System.Object through System.Runtime, as assemblies compiled by a Unity 7 editor do.
/// </remarks>
internal static class CoreClrTestPlayer
{
	public const string Root = "/game";
	public const string GameName = "Game";
	public const string DataFolder = $"{Root}/{GameName}_Data";
	public const string RootManagedFolder = $"{Root}/Managed";
	public const string DataManagedFolder = $"{DataFolder}/Managed";
	public const string GameTypeNamespace = "Game";
	public const string GameTypeName = "Thing";

	private static readonly Version FacadeTargetVersion = new(0, 0, 0, 0);

	/// <summary>
	/// The ECMA public key, whose token b77a5c561934e089 is one of the keys the .NET class library is signed with.
	/// </summary>
	public static byte[] EcmaPublicKey => [0, 0, 0, 0, 0, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0];

	/// <summary>
	/// The executable and the data folder, which every Windows player has.
	/// </summary>
	public static VirtualFileSystem CreateWindowsPlayer()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create(Root);
		fileSystem.Directory.Create(DataFolder);
		WriteFile(fileSystem, $"{Root}/{GameName}.exe", [0]);
		WriteFile(fileSystem, $"{Root}/UnityPlayer.dll", [0]);
		return fileSystem;
	}

	/// <summary>
	/// Writes a file and rewinds it.
	/// </summary>
	/// <remarks>
	/// Every stream a <see cref="VirtualFileSystem"/> opens for a file shares one position, which writing leaves at the end.
	/// Rewinding makes later reads start at the beginning, as they do on a real file system.
	/// </remarks>
	public static void WriteFile(VirtualFileSystem fileSystem, string path, byte[] contents)
	{
		fileSystem.File.WriteAllBytes(path, contents);
		using SmartStream stream = fileSystem.File.OpenRead(path);
		stream.Position = 0;
	}

	/// <summary>
	/// A Unity 7 CoreCLR player: the class library and the game's assemblies in a Managed folder next to the executable.
	/// </summary>
	/// <param name="withCoreLibrary">Whether System.Private.CoreLib.dll is in the Managed folder.</param>
	/// <param name="withNativeRuntime">Whether the native runtime is in CoreCLR/native.</param>
	public static VirtualFileSystem CreateCoreClrPlayer(bool withCoreLibrary = true, bool withNativeRuntime = true)
	{
		VirtualFileSystem fileSystem = CreateWindowsPlayer();
		WriteCoreClrAssemblies(fileSystem, RootManagedFolder, withCoreLibrary);
		if (withNativeRuntime)
		{
			fileSystem.Directory.Create($"{Root}/CoreCLR/native");
			WriteFile(fileSystem, $"{Root}/CoreCLR/native/coreclr.dll", [0]);
		}
		return fileSystem;
	}

	/// <summary>
	/// Writes the class library and the game assembly of a CoreCLR player into a folder.
	/// </summary>
	public static void WriteCoreClrAssemblies(VirtualFileSystem fileSystem, string folder, bool withCoreLibrary = true)
	{
		fileSystem.Directory.Create(folder);
		if (withCoreLibrary)
		{
			WriteFile(fileSystem, $"{folder}/System.Private.CoreLib.dll", PrivateCoreLib());
		}
		WriteFile(fileSystem, $"{folder}/mscorlib.dll", Facade("mscorlib", new Version(4, 0, 0, 0)));
		WriteFile(fileSystem, $"{folder}/System.Runtime.dll", Facade("System.Runtime", new Version(10, 0, 0, 0), EcmaPublicKey));
		WriteFile(fileSystem, $"{folder}/Assembly-CSharp.dll", GameAssembly());
	}

	/// <summary>
	/// A Mono player: a real mscorlib and the game's assemblies in the data folder.
	/// </summary>
	public static VirtualFileSystem CreateMonoPlayer()
	{
		VirtualFileSystem fileSystem = CreateWindowsPlayer();
		fileSystem.Directory.Create(DataManagedFolder);
		WriteFile(fileSystem, $"{DataManagedFolder}/mscorlib.dll", Mscorlib());
		WriteFile(fileSystem, $"{DataManagedFolder}/Assembly-CSharp.dll", [0]);
		return fileSystem;
	}

	/// <summary>
	/// Detects the platform of the folder, as the importer does.
	/// </summary>
	public static PlatformGameStructure? Detect(VirtualFileSystem fileSystem, string path = Root)
	{
		PlatformChecker.CheckPlatform([path], fileSystem, out PlatformGameStructure? platform, out _);
		return platform;
	}

	/// <summary>
	/// Detects the folders given directly, without a player around them.
	/// </summary>
	public static MixedGameStructure? DetectMixed(VirtualFileSystem fileSystem, string path)
	{
		PlatformChecker.CheckPlatform([path], fileSystem, out _, out MixedGameStructure? mixed);
		return mixed;
	}

	/// <summary>
	/// The CoreCLR core library, which defines System.Object and System.ValueType.
	/// </summary>
	public static byte[] PrivateCoreLib()
	{
		AssemblyDefinition assembly = new("System.Private.CoreLib", new Version(10, 0, 0, 0));
		ModuleDefinition module = new("System.Private.CoreLib.dll");
		assembly.Modules.Add(module);
		TypeDefinition systemObject = new("System", "Object", TypeAttributes.Public | TypeAttributes.Class);
		module.TopLevelTypes.Add(systemObject);
		module.TopLevelTypes.Add(new TypeDefinition("System", "ValueType", TypeAttributes.Public | TypeAttributes.Abstract, systemObject));
		return Write(module);
	}

	/// <summary>
	/// The core library of a Mono player, which defines System.Object itself.
	/// </summary>
	public static byte[] Mscorlib()
	{
		AssemblyDefinition assembly = new("mscorlib", new Version(4, 0, 0, 0));
		ModuleDefinition module = new("mscorlib.dll");
		assembly.Modules.Add(module);
		module.TopLevelTypes.Add(new TypeDefinition("System", "Object", TypeAttributes.Public | TypeAttributes.Class));
		return Write(module);
	}

	/// <summary>
	/// A facade that forwards System.Object and System.ValueType to System.Private.CoreLib.
	/// </summary>
	/// <param name="publicKey">The public key the facade is signed with, or null for none.</param>
	public static byte[] Facade(string name, Version version, byte[]? publicKey = null)
	{
		AssemblyReference target = new("System.Private.CoreLib", FacadeTargetVersion);
		AssemblyDefinition assembly = new(name, version);
		assembly.PublicKey = publicKey;
		assembly.HasPublicKey = publicKey is not null;
		ModuleDefinition module = new($"{name}.dll", target);
		assembly.Modules.Add(module);
		module.AssemblyReferences.Add(target);
		module.ExportedTypes.Add(Forwarder(target, "System", "Object"));
		module.ExportedTypes.Add(Forwarder(target, "System", "ValueType"));
		return Write(module);
	}

	/// <summary>
	/// An assembly without types, for tests that only depend on assembly names and signatures.
	/// </summary>
	/// <param name="publicKey">The public key the assembly is signed with, or null for none.</param>
	public static byte[] EmptyAssembly(string name, byte[]? publicKey = null)
	{
		AssemblyReference systemRuntime = new("System.Runtime", new Version(10, 0, 0, 0));
		AssemblyDefinition assembly = new(name, new Version(1, 0, 0, 0));
		assembly.PublicKey = publicKey;
		assembly.HasPublicKey = publicKey is not null;
		ModuleDefinition module = new($"{name}.dll", systemRuntime);
		assembly.Modules.Add(module);
		return Write(module);
	}

	private static ExportedType Forwarder(AssemblyReference target, string @namespace, string name)
	{
		ExportedType type = new(target, @namespace, name);
		type.Attributes = TypeAttributes.Forwarder;
		return type;
	}

	/// <summary>
	/// The game's assembly, built like the editor builds it: version 0.0.0.0 and System.Object referenced through System.Runtime.
	/// </summary>
	public static byte[] GameAssembly()
	{
		AssemblyReference systemRuntime = new("System.Runtime", new Version(10, 0, 0, 0));
		AssemblyDefinition assembly = new("Assembly-CSharp", new Version(0, 0, 0, 0));
		ModuleDefinition module = new("Assembly-CSharp.dll", systemRuntime);
		assembly.Modules.Add(module);
		module.AssemblyReferences.Add(systemRuntime);
		TypeReference systemObject = new(module, systemRuntime, "System", "Object");
		TypeDefinition type = new(GameTypeNamespace, GameTypeName, TypeAttributes.Public | TypeAttributes.Class, systemObject);
		MethodDefinition method = new("Run", MethodAttributes.Public | MethodAttributes.HideBySig, MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));
		method.CilMethodBody = new CilMethodBody();
		method.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
		type.Methods.Add(method);
		module.TopLevelTypes.Add(type);
		return Write(module);
	}

	private static byte[] Write(ModuleDefinition module)
	{
		using MemoryStream stream = new();
		module.Write(stream);
		return stream.ToArray();
	}
}
