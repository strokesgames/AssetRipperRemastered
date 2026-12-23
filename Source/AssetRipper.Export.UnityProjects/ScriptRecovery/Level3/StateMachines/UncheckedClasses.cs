using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// The classes of iterators and async methods that nothing here has checked, because they do not have the name that C# compilers give them.
/// </summary>
/// <remarks>
/// Everything in the recovery finds such a class by its name, but the decompiler only looks at the attribute and the interface. Obfuscated
/// libraries have other names for these classes, and so do older compilers. The decompiler would put <c>yield return</c> or <c>await</c>
/// into the source without anyone having looked at the class, so it has to be shown as it is.
/// </remarks>
internal static class UncheckedClasses
{
	private const string Enumerator = "System.Collections.IEnumerator";
	private const string AsyncMachine = "System.Runtime.CompilerServices.IAsyncStateMachine";
	private const string GetterPrefix = "get_";

	/// <summary>
	/// Shows the class of a method in the source, if the decompiler would convert it and nobody has decided that it may.
	/// </summary>
	/// <param name="method">Any method.</param>
	/// <param name="isRecovered">Whether a method has a body that does the same as the machine code, and not a stub.</param>
	/// <param name="isChecked">Whether an iterator may be converted.</param>
	/// <returns>False if the class stays hidden, so that the method must not have a body.</returns>
	public static bool TryShow(MethodDefinition method, Func<MethodDefinition, bool> isRecovered, Predicate<TypeDefinition> isChecked)
	{
		if (!method.Name!.Value.EndsWith("MoveNext", StringComparison.Ordinal) || method.DeclaringType is not { DeclaringType: { } home } type
			|| !HoistedObjects.IsHidden(type) || !isRecovered(method) || isChecked(type))
		{
			return true;
		}
		bool isIterator = Implements(type, Enumerator);
		if (!isIterator && !Implements(type, AsyncMachine))
		{
			return true;
		}
		// Without the code of the method that starts it, the decompiler has nothing to convert.
		MethodDefinition[] starts = [.. isIterator ? SourceNames.FindIterators(type) : home.Methods.Where(m => AsyncClasses.FindClass(m) == type)];
		if (starts.Length > 0 && !starts.Any(isRecovered))
		{
			return true;
		}
		HoistedObjects.RemoveMark(type);
		RestoreNames(type);
		return !HoistedObjects.IsHidden(type);
	}

	/// <summary>
	/// Gives the properties that implement an interface the names that they have there. In a generic class, the decompiler takes the name of
	/// the property itself, and an obfuscator has changed that one.
	/// </summary>
	private static void RestoreNames(TypeDefinition type)
	{
		foreach (PropertyDefinition property in type.Properties)
		{
			if (property.GetMethod is { } get && type.MethodImplementations.FirstOrDefault(i => i.Body == get).Declaration?.Name?.Value is { } name && name.StartsWith(GetterPrefix, StringComparison.Ordinal))
			{
				property.Name = name[GetterPrefix.Length..];
			}
		}
	}

	private static bool Implements(TypeDefinition type, string name)
	{
		return type.Interfaces.Any(i => i.Interface?.FullName == name);
	}
}
