using System.Reflection;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// The static fields that matter for one method, in both builds.
/// </summary>
internal sealed class UsedFields
{
	/// <summary>
	/// The fields of the first build that code can change.
	/// </summary>
	public FieldInfo[] FirstVariables { get; }

	/// <summary>
	/// The same fields of the second build.
	/// </summary>
	public FieldInfo[] SecondVariables { get; }

	/// <summary>
	/// The fields of the first build that always refer to the same object.
	/// </summary>
	public FieldInfo[] FirstConstants { get; }

	/// <summary>
	/// The same fields of the second build.
	/// </summary>
	public FieldInfo[] SecondConstants { get; }

	/// <param name="first">The first build.</param>
	/// <param name="second">The second build.</param>
	/// <param name="names">The names of the fields that matter, each with its type.</param>
	public UsedFields(WorldTypes first, WorldTypes second, HashSet<string> names)
	{
		FirstVariables = Choose(first.Variables, names);
		SecondVariables = Choose(second.Variables, names);
		FirstConstants = Choose(first.Constants, names);
		SecondConstants = Choose(second.Constants, names);
	}

	private static FieldInfo[] Choose(FieldInfo[] fields, HashSet<string> names)
	{
		return [.. fields.Where(f => names.Contains($"{f.DeclaringType!.FullName}::{f.Name}"))];
	}
}
