using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// Whether a method still does the same as before the repair.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<LogicResult>))]
public enum LogicResult
{
	/// <summary>
	/// It has the same instructions, or it is proven to do the same.
	/// </summary>
	Same,
	/// <summary>
	/// It does the same everywhere it was compared, which is not everywhere.
	/// </summary>
	SameWhereCompared,
	/// <summary>
	/// The comparison could not decide.
	/// </summary>
	NotComparable,
	/// <summary>
	/// It does something else.
	/// </summary>
	Different,
	/// <summary>
	/// It does not exist any more.
	/// </summary>
	Missing,
	/// <summary>
	/// The compiler made it, for example for a lambda, so there is no method of the game to compare it with.
	/// </summary>
	MadeByCompiler,
	/// <summary>
	/// There was no code before the repair already.
	/// </summary>
	EmptyBefore,
}
