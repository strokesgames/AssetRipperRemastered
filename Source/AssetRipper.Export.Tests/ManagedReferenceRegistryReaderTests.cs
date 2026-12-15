using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Endian;
using AssetRipper.Primitives;
using AssetRipper.SerializationLogic;

namespace AssetRipper.Export.Tests;

/// <summary>
/// Tests for reading the managed reference registry of a script with [SerializeReference] fields.
/// </summary>
internal class ManagedReferenceRegistryReaderTests
{
	private const string ValueFieldName = "value";

	[Test]
	public async Task RegistryWithTheUnsupportedFormatIsReadAsEmpty()
	{
		SerializableStructure structure = new ScriptWithRegistry().CreateSerializableStructure();
		// The value 11, then a registry whose format is 0, Unity's unsupported format, with nothing after it.
		byte[] data = Convert.FromHexString("0B000000" + "00000000");

		int position = ReadStructure(structure, data);

		SerializableStructure registry = structure[ManagedReferenceTypes.RegistryFieldName].AsStructure;
		using (Assert.Multiple())
		{
			await Assert.That(structure[ValueFieldName].AsInt32).IsEqualTo(11);
			await Assert.That(registry[ManagedReferenceTypes.VersionFieldName].AsInt32).IsEqualTo(0);
			await Assert.That(registry[ManagedReferenceTypes.ReferenceIdsFieldName].AsAssetArray.Length).IsEqualTo(0);
			await Assert.That(position).IsEqualTo(data.Length);
		}
	}

	[Test]
	public async Task RegistryWithAnUnknownFormatIsStillRejected()
	{
		SerializableStructure structure = new ScriptWithRegistry().CreateSerializableStructure();
		byte[] data = Convert.FromHexString("0B000000" + "04000000");

		await Assert.That(() => ReadStructure(structure, data)).ThrowsExactly<NotSupportedException>();
	}

	/// <summary>
	/// Reads <paramref name="structure"/> from <paramref name="data"/> and returns the position the reader ends at.
	/// </summary>
	private static int ReadStructure(SerializableStructure structure, byte[] data)
	{
		EndianSpanReader reader = new(data, EndianType.LittleEndian);
		structure.Read(ref reader, new UnityVersion(2022, 3), default, ITypeResolver.Null);
		return reader.Position;
	}

	/// <summary>
	/// A script with an int field followed by the managed reference registry, as for a MonoBehaviour with [SerializeReference] fields.
	/// </summary>
	private sealed class ScriptWithRegistry : SerializableType
	{
		public ScriptWithRegistry() : base("Example", PrimitiveType.Complex, "Script")
		{
			Fields = [new(SerializablePrimitiveType.GetOrCreate(PrimitiveType.Int), 0, ValueFieldName, false), ManagedReferenceTypes.RegistryField];
			MaxDepth = ManagedReferenceTypes.Registry.MaxDepth + 1;
		}
	}
}
