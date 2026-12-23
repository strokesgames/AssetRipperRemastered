using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using Cpp2IL.Core.Model.Contexts;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Reads the tables of field offsets and type sizes through Cpp2IL.
/// </summary>
internal sealed class GameFieldTables : IFieldTables
{
	private const int HeaderSize = 16;
	private readonly GameMetadata metadata;

	public GameFieldTables(GameMetadata metadata)
	{
		this.metadata = metadata;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// In Unity 2019, the offsets of a class can be where the file has no bytes, because the compiler leaves out arrays that are zero.
	/// Cpp2IL then reads something else. Only a class whose one field is static has nothing but zeros there.
	/// </remarks>
	public int? GetOffset(FieldDefinition field)
	{
		// Thread-local fields have the highest bit set or the offset -1.
		return metadata.Find(field) is { BackingData: not null, DeclaringType.GenericParameters.Count: 0 } context && context.DefaultOffset >= 0
			? IsOnlyStaticField(field) ? 0 : context.DefaultOffset
			: null;
	}

	/// <summary>
	/// Whether a field is alone in the static storage of its class, so that the storage starts with it. Constants have no storage.
	/// </summary>
	public static bool IsOnlyStaticField(FieldDefinition field)
	{
		return field is { IsStatic: true, IsLiteral: false } && field.DeclaringType!.Fields.Count(f => f.IsStatic && !f.IsLiteral) == 1;
	}

	/// <inheritdoc/>
	public bool? IsThreadLocal(FieldDefinition field)
	{
		return metadata.Find(field) is { BackingData: not null } context ? context.DefaultOffset < 0 : null;
	}

	/// <inheritdoc/>
	public int? GetSize(TypeDefinition structure)
	{
		// The table counts the header of the object that a boxed value is in.
		return metadata.Find(structure) is { Definition: { } definition, GenericParameters.Count: 0 } && definition.RawSizes.instance_size is > HeaderSize and < int.MaxValue and { } size
			? (int)size - HeaderSize
			: null;
	}
}
