using LibCpp2IL.BinaryStructures;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Checks what the witness makes of the offsets in the metadata.
/// </summary>
internal class WitnessTypeTests
{
	/// <summary>
	/// The table of a type with one static field can be missing in the file. Then its offset is a random number, and the field is at the start.
	/// </summary>
	[Test]
	[Arguments(5424, 4, 0, 0)]
	[Arguments(-1978, 8, 0, 0)]
	[Arguments(8, 16, 0, 8)]
	[Arguments(0, 4, 0, 0)]
	[Arguments(-1, 8, 8, -1)]
	public async Task OffsetOutsideOfTheStorageIsNotBelieved(int offset, int storage, int threadStorage, int expected)
	{
		await Assert.That(WitnessType.RepairStaticOffset(offset, storage, threadStorage)).IsEqualTo(expected);
	}

	/// <summary>
	/// A generic class can extend another one with its own parameter. Its fields can be found although nobody knows the size of that one yet.
	/// </summary>
	[Test]
	public async Task FieldsBehindAnOpenBaseClassCanBeFound()
	{
		WitnessType open = new(null!, Il2CppTypeEnum.IL2CPP_TYPE_VAR, null, [], null, 0, "!0");
		using (Assert.Multiple())
		{
			await Assert.That(() => open.InstanceSize).Throws<NotPossibleException>();
			await Assert.That(WitnessType.GetFieldStart(false, open)).IsEqualTo(WitnessType.HeaderSize);
			await Assert.That(WitnessType.GetFieldStart(false, null)).IsEqualTo(WitnessType.HeaderSize);
			await Assert.That(WitnessType.GetFieldStart(true, null)).IsEqualTo(0);
		}
	}
}
