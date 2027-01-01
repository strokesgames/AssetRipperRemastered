using LibCpp2IL.Metadata;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// A field of a <see cref="WitnessType"/>.
/// </summary>
/// <param name="Definition">What the metadata says about it.</param>
/// <param name="Owner">The type that declares it.</param>
/// <param name="Type">The type of its value, with the arguments of a generic owner.</param>
/// <param name="Offset">
/// Where it is: in an object counted from its start, in a structure from the start of the value, and for a static field from the start of
/// the static fields. Negative if every thread has its own value.
/// </param>
/// <param name="IsStatic">Whether there is only one.</param>
/// <param name="IsConstant">Whether it only exists in the metadata.</param>
internal sealed record WitnessField(Il2CppFieldDefinition Definition, WitnessType Owner, WitnessType Type, int Offset, bool IsStatic, bool IsConstant)
{
	/// <summary>
	/// The name.
	/// </summary>
	public string Name => Definition.Name ?? "";

	/// <summary>
	/// Whether every thread has its own value.
	/// </summary>
	public bool IsOfThread => IsStatic && Offset < 0;
}
