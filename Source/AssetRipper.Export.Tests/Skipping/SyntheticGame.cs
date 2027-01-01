using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.IO.Writing;
using AssetRipper.Export.Tests.Unity7;
using AssetRipper.IO.Endian;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.IO.Files.SerializedFiles.Parser;
using AssetRipper.IO.Files.SerializedFiles.Parser.TypeTrees;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_49;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// Writes the files of small games, which tests can then damage.
/// </summary>
internal static class SyntheticGame
{
	public static UnityVersion Version { get; } = new(2022, 3, 0, UnityVersionType.Final, 1);

	/// <summary>
	/// The data folder of a Windows player, which holds the serialized files.
	/// </summary>
	public const string DataFolder = CoreClrTestPlayer.DataFolder;

	/// <summary>
	/// Creates a Windows player without any game files.
	/// </summary>
	public static VirtualFileSystem CreatePlayer() => CoreClrTestPlayer.CreateWindowsPlayer();

	/// <summary>
	/// Writes a file into the data folder of the player.
	/// </summary>
	public static void AddFile(VirtualFileSystem fileSystem, string name, byte[] contents)
	{
		CoreClrTestPlayer.WriteFile(fileSystem, $"{DataFolder}/{name}", contents);
	}

	/// <summary>
	/// Writes a serialized file with one text asset for each name. Their path IDs start at 1.
	/// </summary>
	/// <param name="names">The names of the text assets.</param>
	/// <param name="dependency">The file that this one depends on, or null.</param>
	/// <param name="change">Changes the objects before the file is written, or null.</param>
	public static byte[] CreateTextFile(string[] names, string? dependency = null, Action<List<ObjectInfo>>? change = null)
	{
		return CreateFile(collection =>
		{
			foreach (string name in names)
			{
				ITextAsset textAsset = collection.CreateTextAsset();
				textAsset.Name = name;
				textAsset.Script_C49 = $"content of {name}";
			}
		}, dependency, change);
	}

	/// <summary>
	/// Writes a serialized file. The path IDs of the assets start at 1.
	/// </summary>
	/// <param name="addAssets">Creates the assets of the file.</param>
	/// <param name="dependency">The file that this one depends on, or null.</param>
	/// <param name="change">Changes the objects before the file is written, or null.</param>
	/// <param name="typeTrees">The type trees that the file has for its classes, or null. All their names have to be in <see cref="CommonString"/>.</param>
	public static byte[] CreateFile(Action<ProcessedAssetCollection> addAssets, string? dependency = null, Action<List<ObjectInfo>>? change = null, Dictionary<ClassIDType, TypeTreeNode[]>? typeTrees = null)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(Version);
		addAssets(collection);

		SerializedFileBuilder builder = new();
		builder.Generation = FormatVersion.LargeFilesSupport;
		builder.Version = Version;
		builder.Platform = BuildTarget.StandaloneWin64Player;
		builder.EndianType = EndianType.LittleEndian;
		builder.HasTypeTree = typeTrees is not null;
		foreach (IUnityObjectBase asset in collection)
		{
			int typeIndex = builder.Types.FindIndex(type => type.TypeID == asset.ClassID);
			if (typeIndex < 0)
			{
				typeIndex = builder.Types.Count;
				builder.Types.Add(CreateType((ClassIDType)asset.ClassID, typeTrees));
			}
			ObjectInfo info = new(builder.Types[typeIndex]);
			info.FileID = asset.PathID;
			info.SerializedTypeIndex = typeIndex;
			info.ObjectData = Write(asset);
			builder.Objects.Add(info);
		}
		change?.Invoke(builder.Objects);
		if (dependency is not null)
		{
			FileIdentifier identifier = new();
			identifier.PathName = dependency;
			identifier.PathNameOrigin = dependency;
			identifier.AssetPath = Utf8String.Empty;
			builder.Dependencies.Add(identifier);
		}

		using MemoryStream stream = new();
		builder.Build().Write(stream);
		return stream.ToArray();
	}

	private static SerializedType CreateType(ClassIDType classID, Dictionary<ClassIDType, TypeTreeNode[]>? typeTrees)
	{
		SerializedType type = new();
		type.TypeID = (int)classID;
		type.ScriptTypeIndex = (short)(classID == ClassIDType.MonoBehaviour ? 0 : -1);
		foreach (TypeTreeNode node in typeTrees?.GetValueOrDefault(classID) ?? [])
		{
			node.TypeStrOffset = GetCommonStringOffset(node.Type);
			node.NameStrOffset = GetCommonStringOffset(node.Name);
			type.OldType.Nodes.Add(node);
		}
		return type;
	}

	/// <summary>
	/// The highest bit tells that the name is in the engine's own list, and not in the file.
	/// </summary>
	private static uint GetCommonStringOffset(string name) => 0x80000000 | CommonString.StringBuffer.Single(pair => pair.Value == name).Key;

	private static byte[] Write(IUnityObjectBase asset)
	{
		using MemoryStream stream = new();
		using (AssetWriter writer = new(stream, asset.Collection))
		{
			asset.WriteRelease(writer);
		}
		return stream.ToArray();
	}
}
