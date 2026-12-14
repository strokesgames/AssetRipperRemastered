using AssetRipper.Assets;
using AssetRipper.Import.Logging;
using AssetRipper.IO.Endian;
using AssetRipper.SourceGenerated;
using System.Buffers.Binary;

namespace AssetRipper.Import.AssetCreation;

/// <summary>
/// Release fields that Unity 7 appends to engine classes whose layout is otherwise the newest known one.
/// </summary>
/// <remarks>
/// The known layouts end with Unity 6. When a Unity 7 object reads correctly up to bytes that are exactly one field
/// Unity 7 is known to append, the object is kept and the field is skipped. Only fields verified against real Unity 7
/// player data are listed here; anything else is still reported as an unreadable object.
/// </remarks>
internal static class Unity7AppendedFields
{
	private const ushort FirstUnity7Version = 7000;

	/// <summary>
	/// Whether the bytes left after reading <paramref name="asset"/> are exactly a field that Unity 7 appends to its class.
	/// </summary>
	/// <param name="asset">The asset, read with the newest known layout.</param>
	/// <param name="remaining">The bytes the layout did not read.</param>
	public static bool IsKnownAppendedField(IUnityObjectBase asset, ReadOnlySpan<byte> remaining)
	{
		if (asset.Collection.Version.LessThan(FirstUnity7Version))
		{
			return false;
		}
		if ((ClassIDType)asset.ClassID == ClassIDType.BuildSettings && IsIntVector(remaining, asset.Collection.EndianType, out int count))
		{
			// Unity 7 appends vector<int> m_GraphicsAPIUGKFlags. The scene list and every other field come before it.
			Logger.Info(LogCategory.Import, $"BuildSettings ends with the Unity 7 field m_GraphicsAPIUGKFlags ({count} entries), which is skipped.");
			return true;
		}
		return false;
	}

	/// <summary>
	/// Whether the bytes are a 32-bit count followed by exactly that many 32-bit integers.
	/// </summary>
	private static bool IsIntVector(ReadOnlySpan<byte> bytes, EndianType endianType, out int count)
	{
		if (bytes.Length < sizeof(int))
		{
			count = 0;
			return false;
		}
		count = endianType == EndianType.BigEndian ? BinaryPrimitives.ReadInt32BigEndian(bytes) : BinaryPrimitives.ReadInt32LittleEndian(bytes);
		return count >= 0 && bytes.Length - sizeof(int) == sizeof(int) * (long)count;
	}
}
