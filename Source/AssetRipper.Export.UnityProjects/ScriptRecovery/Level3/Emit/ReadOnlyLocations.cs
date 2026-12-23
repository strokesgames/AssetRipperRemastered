using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// What the source says about locations that only can be read: <c>in</c> parameters and <c>readonly</c> methods and structures.
/// </summary>
/// <remarks>
/// C# copies such a location before it calls a method that might change it. The machine code would have that copy, too, so a call
/// without one is only the same if the source promises that the method changes nothing.
/// </remarks>
internal static class ReadOnlyLocations
{
	private const string AttributeNamespace = "System.Runtime.CompilerServices";

	/// <summary>
	/// Whether a method takes an argument as a location that it only reads. The first argument of an instance method is <c>this</c>.
	/// </summary>
	public static bool IsReadOnly(ManagedMethod method, int argument)
	{
		if (method.HasThis && argument == 0)
		{
			return IsMarked(method.Definition) || (method.Owner.Definition is { } owner && IsMarked(owner));
		}
		int number = method.HasThis ? argument - 1 : argument;
		return number < method.Definition.Parameters.Count && method.Definition.Parameters[number].Definition is { } parameter && IsMarked(parameter);
	}

	/// <summary>
	/// Whether an address is in a location that a method got to read only.
	/// </summary>
	public static bool IsIn(ManagedMethod method, Term address)
	{
		while (address.Kind is TermKind.FieldAddress && address.Arguments is [Term container])
		{
			address = container;
		}
		return address.Kind is TermKind.Argument && address.Type is { Kind: ManagedTypeKind.ByReference } && IsReadOnly(method, (int)address.Value);
	}

	private static bool IsMarked(IHasCustomAttribute member)
	{
		foreach (CustomAttribute attribute in member.CustomAttributes)
		{
			if (attribute.Constructor?.DeclaringType is { Namespace.Value: AttributeNamespace, Name.Value: "IsReadOnlyAttribute" })
			{
				return true;
			}
		}
		return false;
	}
}
