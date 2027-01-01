using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Subclasses.CompressedMesh;
using AssetRipper.SourceGenerated.Subclasses.PackedBitVector_Int32;
using AssetRipper.SourceGenerated.Subclasses.PackedBitVector_Quaternionf;
using AssetRipper.SourceGenerated.Subclasses.PackedBitVector_Single;

namespace AssetRipper.SourceGenerated.Extensions.Tests.PackedBitVectorTests;

/// <summary>
/// A damaged number of items is damage of the vector, and not a lack of memory.
/// </summary>
internal class DamagedCountTests
{
	/// <param name="bitSize">The bits of each item. Zero is the interesting one, because the vectors of an uncompressed mesh have no bits.</param>
	[Test]
	[Arguments(0)]
	[Arguments(5)]
	[Arguments(32)]
	public async Task ImpossibleNumberOfItemsIsRejected(int bitSize)
	{
		PackedBitVector_Int32 ints = new();
		ints.NumItems = int.MaxValue;
		ints.BitSize = (byte)bitSize;
		ints.Data = new byte[8];
		PackedBitVector_Single floats = new();
		floats.NumItems = int.MaxValue;
		floats.BitSize = (byte)bitSize;
		floats.Data = new byte[8];

		using (Assert.Multiple())
		{
			await Assert.That(() => ints.UnpackInts()).Throws<InvalidDataException>();
			await Assert.That(() => ints.UnpackUInts()).Throws<InvalidDataException>();
			await Assert.That(() => ints.UnpackUShorts()).Throws<InvalidDataException>();
			await Assert.That(() => floats.Unpack()).Throws<InvalidDataException>();
			await Assert.That(() => floats.Unpack(3, 3)).Throws<InvalidDataException>();
			await Assert.That(() => floats.Unpack(3, 3, 6)).Throws<InvalidDataException>();
		}
	}

	[Test]
	public async Task ImpossibleNumberOfRotationsIsRejected()
	{
		PackedBitVector_Quaternionf rotations = new();
		rotations.NumItems = int.MaxValue;
		rotations.Data = new byte[8];

		await Assert.That(() => rotations.Unpack()).Throws<InvalidDataException>();
	}

	[Test]
	public async Task ImpossibleNumberOfBindPosesIsRejected()
	{
		ICompressedMesh mesh = CompressedMesh.Create(new UnityVersion(4, 7, 2));
		mesh.BindPoses!.NumItems = int.MaxValue;

		await Assert.That(() => mesh.GetBindPoses()).Throws<InvalidDataException>();
	}

	/// <summary>
	/// Eight bytes have room for twelve items of five bits, and four bits are left.
	/// </summary>
	[Test]
	public async Task EveryItemThatHasItsDataIsUnpacked()
	{
		PackedBitVector_Int32 ints = new();
		ints.NumItems = 12;
		ints.BitSize = 5;
		ints.Data = Enumerable.Repeat((byte)0xFF, 8).ToArray();
		uint[] unpacked = ints.UnpackUInts();
		ints.NumItems = 13;

		using (Assert.Multiple())
		{
			await Assert.That(unpacked.SequenceEqual(Enumerable.Repeat(31u, 12))).IsTrue();
			await Assert.That(() => ints.UnpackUInts()).Throws<InvalidDataException>();
		}
	}

	/// <summary>
	/// The bones of a mesh whose vertices all belong to the first bone are stored like this.
	/// </summary>
	[Test]
	public async Task ItemsWithoutBitsAreUnpacked()
	{
		const int Count = 1_000_000;
		PackedBitVector_Int32 ints = new();
		ints.PackUInts(new uint[Count]);

		using (Assert.Multiple())
		{
			await Assert.That(ints.BitSize).IsEqualTo((byte)0);
			await Assert.That(ints.Data).IsEmpty();
			await Assert.That(ints.UnpackUInts().SequenceEqual(new uint[Count])).IsTrue();
		}
	}
}
