using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// The classes that a compiler makes of async methods.
/// </summary>
/// <remarks>
/// Every method of such a class is proven on its own, but nothing checks yet what the decompiler makes of them together. So the source has
/// no <c>await</c>: it shows the class.
/// </remarks>
internal static class AsyncClasses
{
	private const string Attribute = "AsyncStateMachineAttribute";

	/// <summary>
	/// Keeps the decompiler from putting <c>await</c> into a method.
	/// </summary>
	/// <param name="method">Any method.</param>
	/// <param name="isRecovered">Whether a method has a body that does the same as the machine code, and not a stub.</param>
	/// <returns>False if that is only possible if the method has no body.</returns>
	public static bool TryKeep(MethodDefinition method, Func<MethodDefinition, bool> isRecovered)
	{
		CustomAttribute? mark = FindMark(method);
		if (mark is null)
		{
			return true;
		}
		TypeDefinition? states = FindClass(method);
		if (IsLambda(method.Name!))
		{
			// The source shows it as a lambda expression inside of another method, where C# 9 allows no attributes.
			method.CustomAttributes.Remove(mark);
		}
		if (states is null || !isRecovered(method) || !states.Methods.Any(m => m.Name!.Value.EndsWith("MoveNext", StringComparison.Ordinal) && isRecovered(m)))
		{
			return true;
		}
		HoistedObjects.RemoveMark(states);
		// The decompiler takes everything inside of such a class for the work of a compiler.
		return !HoistedObjects.IsHidden(states);
	}

	/// <summary>
	/// The class with the states of an async method, or null if the method is none.
	/// </summary>
	public static TypeDefinition? FindClass(MethodDefinition method)
	{
		return (FindMark(method)?.Signature?.FixedArguments is [{ Element: TypeSignature type }, ..] ? type.GetUnderlyingTypeDefOrRef() : null) as TypeDefinition;
	}

	private static CustomAttribute? FindMark(MethodDefinition method)
	{
		return method.CustomAttributes.FirstOrDefault(a => a.Constructor?.DeclaringType?.Name == Attribute);
	}

	private static bool IsLambda(string name)
	{
		return name.StartsWith('<') && (name.Contains(">b__", StringComparison.Ordinal) || name.Contains(">g__", StringComparison.Ordinal));
	}
}
