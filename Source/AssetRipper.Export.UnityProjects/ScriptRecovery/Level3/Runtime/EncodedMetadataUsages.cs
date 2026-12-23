using System.Buffers.Binary;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The metadata slots since metadata version 27, which hold their own reference until the runtime replaces it.
/// </summary>
/// <remarks>
/// The lowest bit is set in a reference and never in a pointer, and the upper half is zero. A slot is in memory that can be written.
/// Ordinary data can look like that by chance, but no code takes it for a slot: what a method initializes or reads as a handle is
/// one.
/// </remarks>
internal sealed class EncodedMetadataUsages : IMetadataUsages
{
	private readonly INativeImage image;
	private readonly bool hasTypes;

	/// <inheritdoc/>
	public int? ListPosition => null;

	/// <param name="image">The image.</param>
	/// <param name="metadataVersion">The version of the metadata, which decides about the numbers of the kinds.</param>
	public EncodedMetadataUsages(INativeImage image, float metadataVersion)
	{
		this.image = image;
		hasTypes = metadataVersion <= 106.1f;
	}

	/// <inheritdoc/>
	public ImmutableArray<ulong>? FindList(uint number)
	{
		return null;
	}

	/// <inheritdoc/>
	public MetadataUsageReference? Find(ulong address)
	{
		Span<byte> bytes = stackalloc byte[sizeof(ulong)];
		if (address % sizeof(ulong) != 0 || image.IsReadOnly(address, sizeof(ulong)) || !image.TryRead(address, bytes))
		{
			return null;
		}
		ulong value = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
		if (value > uint.MaxValue || (value & 1) == 0 || value >> 29 == 0)
		{
			return null;
		}
		int number = (int)(value >> 29);
		MetadataUsageKind kind = (MetadataUsageKind)(hasTypes || number == 1 ? number : number + 1);
		return kind <= MetadataUsageKind.FieldData ? new MetadataUsageReference(kind, (uint)(value & 0x1FFFFFFF) >> 1) : null;
	}
}
