using AssetRipper.SerializationLogic.Extensions;

namespace AssetRipper.SerializationLogic;

public readonly partial struct FieldSerializer
{
	/// <summary>
	/// Whether the accessibility and the attributes of a field allow Unity to serialize it.
	/// </summary>
	/// <remarks>
	/// This is only one of the conditions. The field can still be left out because of its type, or because it is static, readonly or [NonSerialized].
	/// </remarks>
	public static bool HasSerializableVisibility(FieldDefinition field)
	{
		return field.IsPublic
			|| ShouldHaveHadAllFieldsPublic(field)
			|| field.HasSerializeFieldAttribute()
			|| field.HasSerializeReferenceAttribute();
	}
}
