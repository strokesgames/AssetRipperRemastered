using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// What a repair does to the code of the game.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RepairEffect>))]
public enum RepairEffect
{
	/// <summary>
	/// Nothing. The compiled code has to do the same as before.
	/// </summary>
	SameCode,
	/// <summary>
	/// A constructor of a structure clears all fields first, and does the same after that.
	/// </summary>
	ClearsStructure,
	/// <summary>
	/// A constructor calls a constructor of its base type first, and does the same after that.
	/// </summary>
	CallsBaseConstructor,
	/// <summary>
	/// There is a member that the game does not have.
	/// </summary>
	AddsMember,
	/// <summary>
	/// The code of a method is gone.
	/// </summary>
	EmptiesBody,
	/// <summary>
	/// An attribute or the first value of a field is gone.
	/// </summary>
	RemovesPart,
	/// <summary>
	/// A member is gone.
	/// </summary>
	RemovesMember,
}
