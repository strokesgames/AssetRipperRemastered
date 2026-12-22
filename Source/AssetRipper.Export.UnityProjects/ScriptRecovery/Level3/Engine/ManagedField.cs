using AsmResolver.DotNet;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// A field of a particular type, so a field of a generic class has one object per instance of the class.
/// </summary>
/// <remarks>
/// Produced by <see cref="ManagedModel"/>, which creates one object per field and game. Immutable and safe to share between threads.
/// </remarks>
internal sealed class ManagedField
{
	/// <summary>
	/// The type that declares the field, with its generic arguments.
	/// </summary>
	public ManagedType Owner { get; }

	/// <summary>
	/// The definition of the field.
	/// </summary>
	public FieldDefinition Definition { get; }

	/// <summary>
	/// The type of the field, in which the generic arguments of <see cref="Owner"/> are applied.
	/// </summary>
	public ManagedType Type { get; }

	/// <summary>
	/// Whether the field belongs to the type and not to its instances.
	/// </summary>
	public bool IsStatic => Definition.IsStatic;

	/// <summary>
	/// The name of the field in metadata.
	/// </summary>
	public string Name => Definition.Name ?? "";

	internal ManagedField(ManagedType owner, FieldDefinition definition, ManagedType type)
	{
		Owner = owner;
		Definition = definition;
		Type = type;
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return $"{Owner}::{Name}";
	}
}
