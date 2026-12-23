using AsmResolver.DotNet;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// What C# promises about by-reference arguments.
/// </summary>
internal static class ParameterRules
{
	/// <summary>
	/// Whether a method gives the location behind an argument a value before it reads it: an <c>out</c> parameter, and <c>this</c> of
	/// the constructor of a structure.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="argument">The number of the IL argument, counting <c>this</c>.</param>
	public static bool IsAssignedFirst(ManagedMethod method, int argument)
	{
		if (method.HasThis && argument == 0)
		{
			return method.IsInstanceConstructor && method.Owner.Kind is not ManagedTypeKind.Reference;
		}
		int number = method.HasThis ? argument - 1 : argument;
		return number < method.Definition.Parameters.Count && method.Definition.Parameters[number].Definition is { IsOut: true, IsIn: false };
	}
}
