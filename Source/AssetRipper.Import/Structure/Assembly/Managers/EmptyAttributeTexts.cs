using Cpp2IL.Core.Extensions;
using Cpp2IL.Core.Model.Contexts;
using Cpp2IL.Core.Model.CustomAttributes;
using LibCpp2IL.BinaryStructures;
using System.Text;

namespace AssetRipper.Import.Structure.Assembly.Managers;

/// <summary>
/// Gives the empty texts in the custom attributes of an IL2CPP game back.
/// </summary>
/// <remarks>
/// Since metadata version 29, the values of attributes are in the metadata. An empty text has the length 0 there and no text at all has the
/// length -1, but Cpp2IL reads both as null. Some code does not expect that: <c>[MovedFrom("")]</c> as <c>[MovedFrom(null)]</c> crashes the tool
/// that Unity runs on every library, and then Unity compiles no script of the whole project. The length is lost when Cpp2IL is done, so this
/// reads the values of the attributes with a null text a second time.
/// </remarks>
public static class EmptyAttributeTexts
{
	/// <summary>
	/// The metadata version that has the values of attributes instead of native code that creates them.
	/// </summary>
	private const float FirstVersionWithValues = 29;

	/// <summary>
	/// Corrects the attributes of a member that Cpp2IL has read.
	/// </summary>
	/// <param name="member">The member. If one of its attributes could not be read, those before it are still corrected.</param>
	/// <returns>The number of texts that are empty now and were null before.</returns>
	public static int Restore(HasCustomAttributes member)
	{
		if (member.AppContext.MetadataVersion < FirstVersionWithValues || member.CustomAttributes is not { Count: > 0 } attributes || !attributes.Any(HasNullText))
		{
			return 0;
		}
		return Restore(attributes, member.RawIl2CppCustomAttributeData.ToArray(), member.AppContext);
	}

	/// <summary>
	/// Corrects attributes from the data they were read from.
	/// </summary>
	/// <param name="attributes">The attributes, in the order of the data.</param>
	/// <param name="data">The number of attributes, their constructors, and then the values of each attribute.</param>
	/// <param name="context">The game, which Cpp2IL wants to have for reading a value.</param>
	/// <returns>The number of texts that are empty now and were null before.</returns>
	public static int Restore(IReadOnlyList<AnalyzedCustomAttribute> attributes, byte[] data, ApplicationAnalysisContext context)
	{
		using MemoryStream stream = new(data);
		// Characters outside of texts have two bytes.
		using BinaryReader reader = new(stream, Encoding.Unicode);

		uint count = stream.ReadUnityCompressedUint();
		stream.Position += sizeof(uint) * (long)count;

		int restored = 0;
		foreach (AnalyzedCustomAttribute attribute in attributes)
		{
			restored += RestoreAttribute(attribute, reader, context);
		}
		return restored;
	}

	private static int RestoreAttribute(AnalyzedCustomAttribute attribute, BinaryReader reader, ApplicationAnalysisContext context)
	{
		// The numbers of arguments, fields and properties are known already.
		for (int i = 0; i < 3; i++)
		{
			reader.BaseStream.ReadUnityCompressedUint();
		}

		int restored = 0;
		foreach (BaseCustomAttributeParameter argument in attribute.ConstructorParameters)
		{
			restored += RestoreTypedValue(argument, reader, context);
		}
		foreach (BaseCustomAttributeParameter value in GetNamedValues(attribute))
		{
			restored += RestoreTypedValue(value, reader, context);
			if (reader.BaseStream.ReadUnityCompressedInt() < 0)
			{
				// The field or property belongs to a base type, whose index follows.
				reader.BaseStream.ReadUnityCompressedUint();
			}
		}
		return restored;
	}

	/// <summary>
	/// A value with its type in front of it.
	/// </summary>
	private static int RestoreTypedValue(BaseCustomAttributeParameter value, BinaryReader reader, ApplicationAnalysisContext context)
	{
		reader.ReadByte();
		return RestoreValue(value, reader, context);
	}

	private static int RestoreValue(BaseCustomAttributeParameter value, BinaryReader reader, ApplicationAnalysisContext context)
	{
		switch (value)
		{
			case CustomAttributeEnumParameter enumValue:
				// The type of the enum comes first.
				reader.BaseStream.ReadUnityCompressedInt();
				return RestoreValue(enumValue.UnderlyingPrimitiveParameter, reader, context);
			case CustomAttributeArrayParameter array:
				return RestoreArray(array, reader, context);
			case CustomAttributePrimitiveParameter { PrimitiveType: Il2CppTypeEnum.IL2CPP_TYPE_STRING } text:
				return RestoreText(text, reader);
			default:
				value.ReadFromV29Blob(reader, context);
				return 0;
		}
	}

	private static int RestoreText(CustomAttributePrimitiveParameter text, BinaryReader reader)
	{
		int length = reader.BaseStream.ReadUnityCompressedInt();
		if (length > 0)
		{
			reader.BaseStream.Position += length;
			return 0;
		}
		if (length < 0 || text.PrimitiveValue is not null)
		{
			return 0;
		}
		text.PrimitiveValue = string.Empty;
		return 1;
	}

	private static int RestoreArray(CustomAttributeArrayParameter array, BinaryReader reader, ApplicationAnalysisContext context)
	{
		if (reader.BaseStream.ReadUnityCompressedInt() == -1)
		{
			// There is no array.
			return 0;
		}
		if ((Il2CppTypeEnum)reader.ReadByte() == Il2CppTypeEnum.IL2CPP_TYPE_ENUM)
		{
			reader.BaseStream.ReadUnityCompressedInt();
		}
		bool elementsHaveTypes = reader.ReadBoolean();

		int restored = 0;
		foreach (BaseCustomAttributeParameter element in array.ArrayElements)
		{
			restored += elementsHaveTypes ? RestoreTypedValue(element, reader, context) : RestoreValue(element, reader, context);
		}
		return restored;
	}

	private static bool HasNullText(AnalyzedCustomAttribute attribute)
	{
		return attribute.ConstructorParameters.Concat(GetNamedValues(attribute)).Any(HasNullText);
	}

	private static bool HasNullText(BaseCustomAttributeParameter value)
	{
		return value switch
		{
			CustomAttributePrimitiveParameter primitive => primitive.PrimitiveType == Il2CppTypeEnum.IL2CPP_TYPE_STRING && primitive.PrimitiveValue is null,
			CustomAttributeArrayParameter array => array.ArrayElements.Any(HasNullText),
			_ => false,
		};
	}

	/// <summary>
	/// The values of the fields and then those of the properties, as they are in the data.
	/// </summary>
	private static IEnumerable<BaseCustomAttributeParameter> GetNamedValues(AnalyzedCustomAttribute attribute)
	{
		return attribute.Fields.Select(field => field.Value).Concat(attribute.Properties.Select(property => property.Value));
	}
}
