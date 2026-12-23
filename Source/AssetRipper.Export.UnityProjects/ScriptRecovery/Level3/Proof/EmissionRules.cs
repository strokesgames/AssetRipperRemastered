using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// What IL2CPP adds to an IL instruction and what therefore belongs to the meaning of the instruction.
/// </summary>
/// <remarks>
/// <para>
/// ECMA-335 only says when a static constructor has to have run at the latest. IL2CPP decides for one place, and the machine code
/// shows it, so the proof has to use the same place. These rules were checked against the C++ code that Unity 2021.3, 2022.3 and
/// 6000.3 generate; <c>GeneratedCodeValidation</c> does it again.
/// </para>
/// <para>
/// Creating an object is not here, because the function of the runtime that allocates it also runs the static constructor.
/// </para>
/// </remarks>
internal static class EmissionRules
{
	private const string EagerAttribute = "Il2CppEagerStaticClassConstructionAttribute";

	/// <summary>
	/// The class whose static constructor an access to a static field runs first, or null.
	/// </summary>
	/// <param name="caller">The method that contains the instruction.</param>
	/// <param name="field">The static field.</param>
	public static ManagedType? GetInitializedClass(ManagedMethod caller, ManagedField field)
	{
		return GetInitializedClass(caller, field.Owner);
	}

	/// <summary>
	/// The class whose static constructor a <c>call</c> runs after the arguments are evaluated, or null.
	/// </summary>
	/// <remarks>
	/// That happens for static methods, for methods and constructors of structures, and for the call of a base constructor. A
	/// <c>callvirt</c> and a <c>call</c> of any other method of a class need an object, whose creation has run the static constructor.
	/// </remarks>
	/// <param name="caller">The method that contains the instruction.</param>
	/// <param name="method">The method that is called.</param>
	public static ManagedType? GetInitializedClass(ManagedMethod caller, ManagedMethod method)
	{
		return method.IsStatic || method.IsInstanceConstructor || method.Owner.Kind is not ManagedTypeKind.Reference
			? GetInitializedClass(caller, method.Owner)
			: null;
	}

	/// <summary>
	/// Whether calling a method through the table of its receiver can reach another method.
	/// </summary>
	public static bool IsOverridable(ManagedMethod method)
	{
		return method.Definition is { IsVirtual: true, IsFinal: false } && method.Owner.Definition is { IsSealed: false };
	}

	/// <summary>
	/// The type if a method has to run its static constructor before it uses a static member, or null.
	/// </summary>
	public static ManagedType? GetInitializedClass(ManagedMethod caller, ManagedType type)
	{
		if (!type.HasStaticConstructor)
		{
			return null;
		}
		bool isInStaticConstructor = caller is { IsStatic: true, Definition.IsConstructor: true };
		if (isInStaticConstructor && caller.Owner == type)
		{
			return null;
		}
		// The order of the types that are initialized at the start is open, so among themselves they still have to check.
		bool isInitializedBefore = IsInitializedAtStart(type.Definition!)
			&& !(isInStaticConstructor && caller.Owner.Definition is { } callerType && IsInitializedAtStart(callerType));
		return isInitializedBefore ? null : type;
	}

	/// <summary>
	/// Whether Unity marked a type whose static constructor runs before all other code, for example <c>Vector3</c>.
	/// </summary>
	private static bool IsInitializedAtStart(TypeDefinition type)
	{
		foreach (CustomAttribute attribute in type.CustomAttributes)
		{
			if (attribute.Constructor?.DeclaringType?.Name?.Value == EagerAttribute)
			{
				return true;
			}
		}
		return false;
	}
}
