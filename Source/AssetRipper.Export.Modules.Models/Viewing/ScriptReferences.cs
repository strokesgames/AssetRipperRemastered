using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Metadata;
using AssetRipper.Assets.Traversal;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Endian;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using System.Buffers.Binary;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Finds the assets that the fields of a script refer to.
/// </summary>
/// <remarks>
/// When nobody has read the script yet, the bytes of its fields are enough, like in <see cref="ScriptTexts"/>: a reference is the number
/// of a file and then the number of an asset in it. Other numbers can look the same, so there can be some assets too many.
/// </remarks>
internal static class ScriptReferences
{
	public static IEnumerable<IUnityObjectBase> Find(IMonoBehaviour behaviour)
	{
		AssetCollection collection = behaviour.Collection;
		switch (behaviour.Structure)
		{
			case null:
				return [];
			case UnloadedStructure unloaded:
				return Find(unloaded.StructureData, collection);
			case { } structure:
				Walker walker = new(collection);
				structure.WalkStandard(walker);
				return walker.Found;
		}
	}

	private static List<IUnityObjectBase> Find(ReadOnlySpan<byte> data, AssetCollection collection)
	{
		// Unity 5 made the number of an asset longer.
		int size = sizeof(int) + (collection.Version.GreaterThanOrEquals(5) ? sizeof(long) : sizeof(int));
		List<IUnityObjectBase> found = [];
		for (int i = 0; i <= data.Length - size; i += sizeof(int))
		{
			int file = ReadInt32(data[i..], collection.EndianType);
			if (file < 0 || file >= collection.Dependencies.Count)
			{
				continue;
			}
			ReadOnlySpan<byte> number = data[(i + sizeof(int))..];
			long path = size > 2 * sizeof(int) ? ReadInt64(number, collection.EndianType) : ReadInt32(number, collection.EndianType);
			if (path != 0 && collection.TryGetAsset(file, path, out IUnityObjectBase? asset))
			{
				found.Add(asset);
			}
		}
		return found;
	}

	private static int ReadInt32(ReadOnlySpan<byte> data, EndianType endian)
	{
		return endian is EndianType.LittleEndian ? BinaryPrimitives.ReadInt32LittleEndian(data) : BinaryPrimitives.ReadInt32BigEndian(data);
	}

	private static long ReadInt64(ReadOnlySpan<byte> data, EndianType endian)
	{
		return endian is EndianType.LittleEndian ? BinaryPrimitives.ReadInt64LittleEndian(data) : BinaryPrimitives.ReadInt64BigEndian(data);
	}

	private sealed class Walker(AssetCollection collection) : AssetWalker
	{
		public List<IUnityObjectBase> Found { get; } = [];

		public override void VisitPPtr<TAsset>(PPtr<TAsset> pptr)
		{
			if (collection.TryGetAsset(pptr.FileID, pptr.PathID, out IUnityObjectBase? asset))
			{
				Found.Add(asset);
			}
		}
	}
}
