using AssetRipper.Import.Structure.Assembly.Managers;
using Cpp2IL.Core.Model.CustomAttributes;
using Cpp2IL.Core.Utils;

namespace AssetRipper.Import.Tests.Il2CppMetadata;

/// <summary>
/// The data of these tests has the format of metadata version 29. A compressed number has its sign in the lowest bit, so 0 is 0x00, -1 is 0x01
/// and 2 is 0x04.
/// </summary>
internal class EmptyAttributeTextsTests
{
	private const byte Int32 = 0x08;
	private const byte Text = 0x0E;
	private const byte Object = 0x1C;
	private const byte Array = 0x1D;
	private const byte Type = 0xFF;
	private const byte Null = 0x01;

	[Test]
	public async Task EmptyTextIsNotNull()
	{
		byte[] data = [1, 0, 0, 0, 0, /* arguments, fields, properties */ 1, 0, 0, Text, 0x00];
		List<AnalyzedCustomAttribute> attributes = Read(data);
		await Assert.That(GetValue(attributes[0], 0)).IsNull().Because("Cpp2IL loses the difference, otherwise nothing has to be restored.");

		int restored = EmptyAttributeTexts.Restore(attributes, data, null!);

		using (Assert.Multiple())
		{
			await Assert.That(restored).IsEqualTo(1);
			await Assert.That(GetValue(attributes[0], 0)).IsEqualTo("");
		}
	}

	[Test]
	public async Task NullStaysNull()
	{
		byte[] data = [1, 0, 0, 0, 0, 1, 0, 0, Text, Null];
		List<AnalyzedCustomAttribute> attributes = Read(data);

		int restored = EmptyAttributeTexts.Restore(attributes, data, null!);

		using (Assert.Multiple())
		{
			await Assert.That(restored).IsEqualTo(0);
			await Assert.That(GetValue(attributes[0], 0)).IsNull();
		}
	}

	[Test]
	public async Task ValuesOfAllKindsBeforeAnEmptyTextAreSkipped()
	{
		byte[] data =
		[
			2, 0, 0, 0, 0, 0, 0, 0, 0,
			// [First(5, "Ab", null, (int[])null, new int[] { 1, 2 }, (Type)null)]
			6, 0, 0,
			Int32, 0x0A,
			Text, 0x04, (byte)'A', (byte)'b',
			Text, Null,
			Array, Null,
			Array, 0x04, Int32, 0, 0x02, 0x04,
			Type, Null,
			// [Second("", 3)]
			2, 0, 0,
			Text, 0x00,
			Int32, 0x06,
		];
		List<AnalyzedCustomAttribute> attributes = Read(data);

		int restored = EmptyAttributeTexts.Restore(attributes, data, null!);

		using (Assert.Multiple())
		{
			await Assert.That(restored).IsEqualTo(1);
			await Assert.That(GetValue(attributes[0], 0)).IsEqualTo(5);
			await Assert.That(GetValue(attributes[0], 1)).IsEqualTo("Ab");
			await Assert.That(GetValue(attributes[0], 2)).IsNull();
			await Assert.That(GetElements(attributes[0], 4)).IsEquivalentTo(new object?[] { 1, 2 });
			await Assert.That(GetValue(attributes[1], 0)).IsEqualTo("");
			await Assert.That(GetValue(attributes[1], 1)).IsEqualTo(3);
		}
	}

	[Test]
	public async Task EmptyTextsInArraysAreRestored()
	{
		byte[] data =
		[
			1, 0, 0, 0, 0, 2, 0, 0,
			// new string[] { "", null, "x" }
			Array, 0x06, Text, 0, 0x00, Null, 0x02, (byte)'x',
			// new object[] { 1, "" }
			Array, 0x04, Object, 1, Int32, 0x02, Text, 0x00,
		];
		List<AnalyzedCustomAttribute> attributes = Read(data);

		int restored = EmptyAttributeTexts.Restore(attributes, data, null!);

		using (Assert.Multiple())
		{
			await Assert.That(restored).IsEqualTo(2);
			await Assert.That(GetElements(attributes[0], 0)).IsEquivalentTo(new object?[] { "", null, "x" });
			await Assert.That(GetElements(attributes[0], 1)).IsEquivalentTo(new object?[] { 1, "" });
		}
	}

	[Test]
	public async Task EmptyTextsOfFieldsAndPropertiesAreRestored()
	{
		byte[] data =
		[
			1, 0, 0, 0, 0, 0, 2, 1,
			// The second field of the attribute, the first field of the base type 7, and the first property.
			Text, 0x00, 0x02,
			Text, 0x00, Null, 0x07,
			Text, 0x00, 0x00,
		];
		AnalyzedCustomAttribute attribute = new(null!);
		attribute.Fields.Add(new(null!, CreateNullText(attribute, CustomAttributeParameterKind.Field, 0)));
		attribute.Fields.Add(new(null!, CreateNullText(attribute, CustomAttributeParameterKind.Field, 1)));
		attribute.Properties.Add(new(null!, CreateNullText(attribute, CustomAttributeParameterKind.Property, 0)));

		int restored = EmptyAttributeTexts.Restore([attribute], data, null!);

		await Assert.That(restored).IsEqualTo(3);
	}

	/// <summary>
	/// Reads the attributes like Cpp2IL does. It only needs the game and the constructor for enums, fields and properties.
	/// </summary>
	private static List<AnalyzedCustomAttribute> Read(byte[] data)
	{
		using MemoryStream stream = new(data);
		int count = stream.ReadByte();
		stream.Position += count * sizeof(uint);
		List<AnalyzedCustomAttribute> attributes = [];
		for (int i = 0; i < count; i++)
		{
			attributes.Add(V29AttributeUtils.ReadAttribute(stream, null!, null!));
		}
		return attributes;
	}

	private static CustomAttributePrimitiveParameter CreateNullText(AnalyzedCustomAttribute attribute, CustomAttributeParameterKind kind, int index)
	{
		return new(LibCpp2IL.BinaryStructures.Il2CppTypeEnum.IL2CPP_TYPE_STRING, attribute, kind, index);
	}

	private static object? GetValue(AnalyzedCustomAttribute attribute, int index)
	{
		return ((CustomAttributePrimitiveParameter)attribute.ConstructorParameters[index]).PrimitiveValue;
	}

	private static object?[] GetElements(AnalyzedCustomAttribute attribute, int index)
	{
		CustomAttributeArrayParameter array = (CustomAttributeArrayParameter)attribute.ConstructorParameters[index];
		return [.. array.ArrayElements.Select(element => ((CustomAttributePrimitiveParameter)element).PrimitiveValue)];
	}
}
